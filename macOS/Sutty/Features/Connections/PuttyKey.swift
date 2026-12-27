import CLibssh2
import CommonCrypto
import Foundation

/// Reads PuTTY's PPK files, versions 2 and 3, and turns them into the OpenSSH form libssh2 reads.
/// The key exists only in memory; nothing is written.
enum PuttyKey {
    static func isPuttyKey(_ data: Data) -> Bool { data.starts(with: Data("PuTTY-User-Key-File-".utf8)) }

    static func openSSH(_ file: Data, passphrase: String) throws -> Data {
        var lines = String(decoding: file, as: UTF8.self).split(omittingEmptySubsequences: false, whereSeparator: \.isNewline).map(String.init)[...]
        var fields: [String: String] = [:]
        var blocks: [String: Data] = [:]
        var version = 0
        while let line = lines.popFirst() {
            guard let separator = line.range(of: ": ") else { continue }
            let (name, value) = (String(line[..<separator.lowerBound]), String(line[separator.upperBound...]))
            if name.hasPrefix("PuTTY-User-Key-File-") {
                version = Int(name.dropFirst("PuTTY-User-Key-File-".count)) ?? 0
                fields["type"] = value
            } else if name.hasSuffix("-Lines") {
                guard let count = Int(value), (0...4096).contains(count), lines.count >= count,
                      let data = Data(base64Encoded: lines.prefix(count).joined()) else { throw malformed }
                lines = lines.dropFirst(count)
                blocks[name] = data
            } else {
                fields[name] = value
            }
        }
        guard version == 2 || version == 3, let type = fields["type"], let encryption = fields["Encryption"],
              let publicKey = blocks["Public-Lines"], var secret = blocks["Private-Lines"], let mac = hex(fields["Private-MAC"] ?? "") else {
            throw malformed
        }
        let isEncrypted = encryption != "none"
        guard !isEncrypted || encryption == "aes256-cbc" else { throw ConnectionFailure.keyFile("PPK \(encryption)") }
        if isEncrypted, passphrase.isEmpty { throw ConnectionFailure.passphrase }

        let password = Data(passphrase.utf8)
        var macKey: Data
        if version == 3 {
            macKey = Data()
            if isEncrypted {
                let derived = try argon2(fields, password)
                (macKey, secret) = (derived[48..<80], try decrypt(secret, key: derived[0..<32], vector: derived[32..<48]))
            }
        } else {
            macKey = sha1(Data("putty-private-key-file-mac-key".utf8) + (isEncrypted ? password : Data()))
            if isEncrypted {
                let key = sha1(Data([0, 0, 0, 0]) + password) + sha1(Data([0, 0, 0, 1]) + password)
                secret = try decrypt(secret, key: key.prefix(32), vector: Data(count: 16))
            }
        }
        let covered = [Data(type.utf8), Data(encryption.utf8), Data((fields["Comment"] ?? "").utf8), publicKey, secret].reduce(Data()) { $0 + string($1) }
        guard hmac(covered, key: Data(macKey), isSHA256: version == 3) == mac else {
            throw isEncrypted ? ConnectionFailure.passphrase : malformed
        }
        return try pem(type: type, publicKey: publicKey, secret: secret, comment: fields["Comment"] ?? "")
    }

    private static var malformed: ConnectionFailure { .keyFile("PPK") }

    /// Writes the numbers of the key in the order of an unencrypted openssh-key-v1 file.
    private static func pem(type: String, publicKey: Data, secret: Data, comment: String) throws -> Data {
        var open = Reader(publicKey), hidden = Reader(secret)
        guard try open.string() == Data(type.utf8) else { throw malformed }
        var body = string(Data(type.utf8))
        switch type {
        case "ssh-rsa":
            let (e, n) = (try open.string(), try open.string())
            let (d, p, q, inverse) = (try hidden.string(), try hidden.string(), try hidden.string(), try hidden.string())
            body += string(n) + string(e) + string(d) + string(inverse) + string(p) + string(q)
        case "ssh-ed25519":
            let key = try open.string()
            var seed = try hidden.string()
            // The number may have a leading zero, or be shorter than 32 bytes.
            while seed.count > 32, seed.first == 0 { seed = seed.dropFirst() }
            guard key.count == 32, seed.count <= 32 else { throw malformed }
            seed = Data(count: 32 - seed.count) + seed
            body += string(key) + string(seed + key)
        case "ecdsa-sha2-nistp256", "ecdsa-sha2-nistp384", "ecdsa-sha2-nistp521":
            let (curve, point) = (try open.string(), try open.string())
            body += string(curve) + string(point) + string(try hidden.string())
        default:
            throw ConnectionFailure.keyFile(type)
        }
        let check = UInt32.random(in: 0...UInt32.max)
        var inner = number(check) + number(check) + body + string(Data(comment.utf8))
        var padding: UInt8 = 1
        while inner.count % 8 != 0 {
            inner.append(padding)
            padding += 1
        }
        let whole = Data("openssh-key-v1\0".utf8) + string(Data("none".utf8)) + string(Data("none".utf8)) + string(Data()) + number(1)
            + string(publicKey) + string(inner)
        return Data("-----BEGIN OPENSSH PRIVATE KEY-----\n\(whole.base64EncodedString(options: .lineLength64Characters).replacingOccurrences(of: "\r\n", with: "\n"))\n-----END OPENSSH PRIVATE KEY-----\n".utf8)
    }

    private static func argon2(_ fields: [String: String], _ password: Data) throws -> Data {
        guard let variant = ["Argon2id": "ARGON2ID", "Argon2i": "ARGON2I", "Argon2d": "ARGON2D"][fields["Key-Derivation"] ?? ""],
              let memory = UInt32(fields["Argon2-Memory"] ?? ""), let passes = UInt32(fields["Argon2-Passes"] ?? ""),
              let lanes = UInt32(fields["Argon2-Parallelism"] ?? ""), let salt = hex(fields["Argon2-Salt"] ?? ""),
              // A hostile file must not be able to use up the Mac's memory.
              (8...1_048_576).contains(memory), (1...4096).contains(passes), (1...64).contains(lanes), (8...256).contains(salt.count) else {
            throw malformed
        }
        var output = [UInt8](repeating: 0, count: 80)
        let isDone = password.withUnsafeBytes { password in
            salt.withUnsafeBytes { salt in
                sutty_argon2(variant, password.bindMemory(to: UInt8.self).baseAddress, password.count,
                             salt.bindMemory(to: UInt8.self).baseAddress, salt.count, memory, passes, lanes, &output, output.count)
            }
        }
        guard isDone != 0 else { throw ConnectionFailure.keyFile("Argon2") }
        return Data(output)
    }

    private static func decrypt(_ data: Data, key: Data, vector: Data) throws -> Data {
        guard !data.isEmpty, data.count % kCCBlockSizeAES128 == 0 else { throw malformed }
        var output = [UInt8](repeating: 0, count: data.count)
        var count = 0
        let status = [UInt8](key).withUnsafeBytes { key in
            CCCrypt(CCOperation(kCCDecrypt), CCAlgorithm(kCCAlgorithmAES), 0, key.baseAddress, key.count, [UInt8](vector), [UInt8](data), data.count,
                    &output, output.count, &count)
        }
        guard status == kCCSuccess else { throw malformed }
        return Data(output)
    }

    private static func sha1(_ data: Data) -> Data {
        var digest = [UInt8](repeating: 0, count: Int(CC_SHA1_DIGEST_LENGTH))
        CC_SHA1([UInt8](data), CC_LONG(data.count), &digest)
        return Data(digest)
    }

    private static func hmac(_ data: Data, key: Data, isSHA256: Bool) -> Data {
        var digest = [UInt8](repeating: 0, count: Int(isSHA256 ? CC_SHA256_DIGEST_LENGTH : CC_SHA1_DIGEST_LENGTH))
        CCHmac(CCHmacAlgorithm(isSHA256 ? kCCHmacAlgSHA256 : kCCHmacAlgSHA1), [UInt8](key), key.count, [UInt8](data), data.count, &digest)
        return Data(digest)
    }

    private static func number(_ value: UInt32) -> Data { withUnsafeBytes(of: value.bigEndian) { Data($0) } }
    private static func string(_ data: Data) -> Data { number(UInt32(data.count)) + data }

    private static func hex(_ text: String) -> Data? {
        let digits = Array(text.trimmed)
        guard digits.count % 2 == 0 else { return nil }
        var data = Data()
        for index in stride(from: 0, to: digits.count, by: 2) {
            guard let byte = UInt8(String(digits[index...index + 1]), radix: 16) else { return nil }
            data.append(byte)
        }
        return data
    }

    private struct Reader {
        private var data: Data
        init(_ data: Data) { self.data = data }

        mutating func string() throws -> Data {
            guard data.count >= 4 else { throw PuttyKey.malformed }
            let length = data.prefix(4).reduce(0) { $0 << 8 | Int($1) }
            guard data.count - 4 >= length else { throw PuttyKey.malformed }
            defer { data = data.dropFirst(4 + length) }
            return Data(data.dropFirst(4).prefix(length))
        }
    }
}
