import CLibssh2
import CryptoKit
import Darwin
import Foundation

// Usage: SSHProbe port user folder fingerprint
// Checks libssh2 against a real OpenSSH server on this Mac: host key, sign-in, terminal, SFTP
// and the channel a jump host needs.

let arguments = CommandLine.arguments
precondition(arguments.count == 5, "port user folder fingerprint")
let port = UInt16(arguments[1])!
let user = arguments[2]
let folder = URL(fileURLWithPath: arguments[3])
let fingerprint = arguments[4]
var failures = 0

func check(_ condition: Bool, _ name: String) {
    if !condition { failures += 1 }
    print("\(condition ? "PASS" : "FAIL"): \(name)")
}

struct SSHError: Error { let text: String }

final class Connection {
    let socket: Int32
    let session: OpaquePointer

    init() throws {
        let descriptor = Darwin.socket(AF_INET, SOCK_STREAM, 0)
        socket = descriptor
        var address = sockaddr_in()
        address.sin_family = sa_family_t(AF_INET)
        address.sin_port = port.bigEndian
        address.sin_addr.s_addr = inet_addr("127.0.0.1")
        let connected = withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                connect(descriptor, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
            }
        }
        guard connected == 0, let created = libssh2_session_init_ex(nil, nil, nil, nil) else {
            throw SSHError(text: "no connection")
        }
        session = created
        libssh2_session_set_timeout(session, 20_000)
        guard libssh2_session_handshake(session, socket) == 0 else { throw error("handshake") }
    }

    func error(_ step: String) -> SSHError {
        var message: UnsafeMutablePointer<CChar>?
        let code = libssh2_session_last_error(session, &message, nil, 0)
        return SSHError(text: "\(step): \(code) \(message.map { String(cString: $0) } ?? "")")
    }

    func signIn(key: String, passphrase: String = "") -> Bool {
        libssh2_userauth_publickey_fromfile_ex(
            session, user, UInt32(user.utf8.count), nil, folder.appendingPathComponent(key).path, passphrase) == 0
    }

    func method(_ kind: Int32) -> String { libssh2_session_methods(session, kind).map { String(cString: $0) } ?? "?" }

    func close() {
        _ = libssh2_session_disconnect_ex(session, 11, "done", "")
        _ = libssh2_session_free(session)
        Darwin.close(socket)
    }
}

func run() throws {
    guard libssh2_init(0) == 0 else { throw SSHError(text: "libssh2_init") }
    print("libssh2 \(String(cString: libssh2_version(0)))")

    // Host key
    let main = try Connection()
    var keyLength = 0
    var keyType: Int32 = 0
    guard let hash = libssh2_hostkey_hash(main.session, LIBSSH2_HOSTKEY_HASH_SHA256),
          let key = libssh2_session_hostkey(main.session, &keyLength, &keyType) else { throw main.error("host key") }
    let digest = Data(bytes: hash, count: 32).base64EncodedString().replacingOccurrences(of: "=", with: "")
    check("SHA256:\(digest)" == fingerprint, "the host key fingerprint matches ssh-keygen")
    print("kex \(main.method(LIBSSH2_METHOD_KEX)), host key \(main.method(LIBSSH2_METHOD_HOSTKEY)), "
        + "cipher \(main.method(LIBSSH2_METHOD_CRYPT_CS))")

    guard let known = libssh2_knownhost_init(main.session) else { throw main.error("known hosts") }
    let plain = LIBSSH2_KNOWNHOST_TYPE_PLAIN | LIBSSH2_KNOWNHOST_KEYENC_RAW
    // The known-host key types are the host key types plus one, in the bits above the encoding.
    let type = plain | ((keyType + 1) << LIBSSH2_KNOWNHOST_KEY_SHIFT)
    func compare(_ bytes: UnsafePointer<CChar>, _ length: Int) -> Int32 {
        libssh2_knownhost_checkp(known, "127.0.0.1", Int32(port), bytes, length, plain, nil)
    }
    check(compare(key, keyLength) == LIBSSH2_KNOWNHOST_CHECK_NOTFOUND, "an unknown host is reported as unknown")
    _ = libssh2_knownhost_addc(known, "[127.0.0.1]:\(port)", nil, key, keyLength, nil, 0, type, nil)
    check(compare(key, keyLength) == LIBSSH2_KNOWNHOST_CHECK_MATCH, "a saved host key matches")
    var changed = Array(UnsafeBufferPointer(start: key, count: keyLength))
    changed[keyLength - 1] ^= 1
    check(compare(changed, keyLength) == LIBSSH2_KNOWNHOST_CHECK_MISMATCH, "a changed host key is reported")
    libssh2_knownhost_free(known)

    // Sign-in
    for name in ["ed25519", "rsa", "ecdsa"] {
        let other = try Connection()
        check(other.signIn(key: name), "a \(name) key signs in")
        other.close()
    }
    let locked = try Connection()
    check(!locked.signIn(key: "locked", passphrase: "wrong"), "a wrong passphrase is refused")
    check(locked.signIn(key: "locked", passphrase: "synthetic"), "a key with a passphrase signs in")
    locked.close()
    let stranger = try Connection()
    check(!stranger.signIn(key: "stranger"), "a key the server does not know is refused")
    check(libssh2_userauth_authenticated(stranger.session) == 0, "a refused key leaves the session signed out")
    stranger.close()

    let viaAgent = try Connection()
    var agentSignedIn = false
    if let agent = libssh2_agent_init(viaAgent.session), libssh2_agent_connect(agent) == 0,
       libssh2_agent_list_identities(agent) == 0 {
        var identity: UnsafeMutablePointer<libssh2_agent_publickey>?
        var previous: UnsafeMutablePointer<libssh2_agent_publickey>?
        while !agentSignedIn, libssh2_agent_get_identity(agent, &identity, previous) == 0 {
            agentSignedIn = libssh2_agent_userauth(agent, user, identity) == 0
            previous = identity
        }
        _ = libssh2_agent_disconnect(agent)
        libssh2_agent_free(agent)
    }
    check(agentSignedIn, "a key in ssh-agent signs in")
    viaAgent.close()

    guard main.signIn(key: "ed25519") else { throw main.error("sign-in") }
    try terminal(main)
    try files(main)
    try jump(main)
    main.close()
    libssh2_exit()
}

func openChannel(_ connection: Connection) throws -> OpaquePointer {
    guard let channel = libssh2_channel_open_ex(connection.session, "session", 7, 2 * 1024 * 1024, 32768, nil, 0) else {
        throw connection.error("channel")
    }
    return channel
}

func terminal(_ connection: Connection) throws {
    let channel = try openChannel(connection)
    let term = "xterm-256color"
    guard libssh2_channel_request_pty_ex(channel, term, UInt32(term.utf8.count), nil, 0, 91, 27, 0, 0) == 0,
          libssh2_channel_process_startup(channel, "shell", 5, nil, 0) == 0 else { throw connection.error("shell") }
    var output = ""
    func expect(_ command: String, _ expected: String, _ name: String) {
        let line = command + "\n"
        _ = libssh2_channel_write_ex(channel, 0, line, line.utf8.count)
        var buffer = [CChar](repeating: 0, count: 32768)
        let end = Date().addingTimeInterval(15)
        while !output.contains(expected), Date() < end {
            let count = libssh2_channel_read_ex(channel, 0, &buffer, buffer.count)
            if count <= 0 { break }
            output += String(decoding: buffer[..<count].map { UInt8(bitPattern: $0) }, as: UTF8.self)
        }
        check(output.contains(expected), name)
    }
    expect("printf 'size=%s\\n' \"$(stty size)\"", "size=27 91", "a remote terminal has the requested size")
    _ = libssh2_channel_request_pty_size_ex(channel, 120, 40, 0, 0)
    expect("sleep 0.3; printf 'now=%s\\n' \"$(stty size)\"", "now=40 120", "a resize reaches the remote terminal")
    expect("printf '%s=%s\\n' 한글 $((6*7))", "한글=42", "Korean text survives the remote terminal")
    _ = libssh2_channel_close(channel)
    _ = libssh2_channel_free(channel)
}

func files(_ connection: Connection) throws {
    guard let sftp = libssh2_sftp_init(connection.session) else { throw connection.error("SFTP") }
    let remoteFolder = folder.appendingPathComponent("원격 폴더").path
    let remote = remoteFolder + "/큰 파일.bin"
    func open(_ path: String, _ flags: Int32, _ kind: Int32 = LIBSSH2_SFTP_OPENFILE) throws -> OpaquePointer {
        guard let handle = libssh2_sftp_open_ex(sftp, path, UInt32(path.utf8.count), UInt(flags), 0o600, kind) else {
            throw connection.error("open \(path): SFTP \(libssh2_sftp_last_error(sftp))")
        }
        return handle
    }
    check(libssh2_sftp_mkdir_ex(sftp, remoteFolder, UInt32(remoteFolder.utf8.count), 0o700) == 0, "a folder with a Korean name is created")

    // Fixed-size pieces, so memory does not grow with the file.
    let size = 64 * 1024 * 1024
    var piece = [UInt8](repeating: 0, count: 256 * 1024)
    var sent = SHA256()
    var start = Date()
    let upload = try open(remote, LIBSSH2_FXF_WRITE | LIBSSH2_FXF_CREAT | LIBSSH2_FXF_EXCL)
    for _ in 0..<(size / piece.count) {
        arc4random_buf(&piece, piece.count)
        sent.update(data: piece)
        var offset = 0
        while offset < piece.count {
            let count = piece.withUnsafeBytes {
                libssh2_sftp_write(upload, $0.baseAddress!.assumingMemoryBound(to: CChar.self) + offset, piece.count - offset)
            }
            guard count > 0 else { throw connection.error("upload") }
            offset += count
        }
    }
    _ = libssh2_sftp_close_handle(upload)
    let uploadSpeed = Double(size) / 1_048_576 / Date().timeIntervalSince(start)

    var received = SHA256()
    var total = 0
    start = Date()
    let download = try open(remote, LIBSSH2_FXF_READ)
    while true {
        let count = piece.withUnsafeMutableBytes {
            libssh2_sftp_read(download, $0.baseAddress!.assumingMemoryBound(to: CChar.self), $0.count)
        }
        guard count >= 0 else { throw connection.error("download") }
        if count == 0 { break }
        received.update(data: piece[..<count])
        total += count
    }
    _ = libssh2_sftp_close_handle(download)
    let downloadSpeed = Double(size) / 1_048_576 / Date().timeIntervalSince(start)
    check(total == size && Data(sent.finalize()) == Data(received.finalize()), "64 MiB uploads and downloads unchanged")
    print(String(format: "loopback upload %.0f MiB/s, download %.0f MiB/s", uploadSpeed, downloadSpeed))

    check((try? open(remote, LIBSSH2_FXF_WRITE | LIBSSH2_FXF_CREAT | LIBSSH2_FXF_EXCL)) == nil, "an existing file is not overwritten")
    let renamed = remoteFolder + "/새 이름.bin"
    check(libssh2_sftp_rename_ex(sftp, remote, UInt32(remote.utf8.count), renamed, UInt32(renamed.utf8.count), 0) == 0, "a file is renamed")

    let list = try open(remoteFolder, 0, LIBSSH2_SFTP_OPENDIR)
    var names: [String] = []
    var name = [CChar](repeating: 0, count: 1024)
    var attributes = LIBSSH2_SFTP_ATTRIBUTES()
    while libssh2_sftp_readdir_ex(list, &name, name.count, nil, 0, &attributes) > 0 { names.append(String(cString: name)) }
    _ = libssh2_sftp_close_handle(list)
    check(names.contains { $0.precomposedStringWithCanonicalMapping == "새 이름.bin" }, "Korean names are listed")
    check(libssh2_sftp_unlink_ex(sftp, renamed, UInt32(renamed.utf8.count)) == 0, "a file is deleted")
    _ = libssh2_sftp_shutdown(sftp)
}

func jump(_ connection: Connection) throws {
    // A jump host carries the second connection inside this kind of channel.
    guard let channel = libssh2_channel_direct_tcpip_ex(connection.session, "127.0.0.1", Int32(port), "127.0.0.1", 0) else {
        throw connection.error("direct-tcpip")
    }
    var buffer = [CChar](repeating: 0, count: 256)
    let count = libssh2_channel_read_ex(channel, 0, &buffer, buffer.count - 1)
    check(count > 0 && String(cString: buffer).hasPrefix("SSH-2.0-"), "a second SSH server is reached through the first")
    _ = libssh2_channel_close(channel)
    _ = libssh2_channel_free(channel)
}

do { try run() } catch let error as SSHError { check(false, error.text) }
print(failures == 0 ? "All SSH library checks passed." : "\(failures) SSH library check(s) failed.")
exit(failures == 0 ? 0 : 1)
