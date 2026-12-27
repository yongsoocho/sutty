import Foundation

/// The answers to --help, --version and arguments that cannot be used.
@MainActor
enum LaunchText {
    static func title(_ request: LaunchRequest) -> String {
        switch request.action {
        case .version: T("Sutty 버전", "Sutty version")
        case .help: T("Sutty 명령줄", "Sutty command line")
        default: T("명령줄 확인", "Check command line")
        }
    }

    static func answer(_ request: LaunchRequest) -> (text: String, exit: LaunchRun.Exit)? {
        switch request.action {
        case .version: ("Sutty \(AppInfo.version)" + (AppInfo.build.isEmpty ? "" : "\nBuild \(AppInfo.build)"), .success)
        case .help: (help, .success)
        case .invalid(let code, let number):
            ("\(code)\(number > 0 ? T(" · \(number)번째 인자", " · argument \(number)") : "")\n\n\(reason(code))\n\nSutty --help", .invalid)
        default: nil
        }
    }

    private static var help: String {
        T("저장 Host 열기:\n\nSutty --host <저장 Host ID 또는 정확한 이름>\n\n버전 확인:\n\nSutty --version\n\nSutty -ssh [user@]host [port | -P port] [-l user] [-i keyfile | -agent] [-hostkey SHA256:…] [-t | -m file]\nSutty -load \"Saved Host\"\n\nSutty -telnet [user@]host [port | -P port] [-l user]\nSutty telnet://host[:port]/\nSutty ssh://[user@]host[:port]/\nSutty sftp://[user@]host[:port]/path\n\n실행 파일은 Sutty.app/Contents/MacOS/Sutty 입니다.\n\nTelnet은 -telnet 또는 telnet:// 주소로 지정한 경우에만 해석합니다. 포트 번호로 프로토콜을 정하지 않습니다. 처음 연결할 때 평문 통신 안내에 동의해야 하며 인자로 생략할 수 없습니다. 로그인 정보는 자동 입력하지 않습니다.\n\n-C는 호환을 위해 허용하며 압축을 켜지 않습니다.\n\n비밀번호와 개인키 암호는 명령줄 인자로 받지 않습니다.",
          "Open a Saved Host:\n\nSutty --host <Saved Host ID or exact name>\n\nShow version:\n\nSutty --version\n\nSutty -ssh [user@]host [port | -P port] [-l user] [-i keyfile | -agent] [-hostkey SHA256:…] [-t | -m file]\nSutty -load \"Saved Host\"\n\nSutty -telnet [user@]host [port | -P port] [-l user]\nSutty telnet://host[:port]/\nSutty ssh://[user@]host[:port]/\nSutty sftp://[user@]host[:port]/path\n\nThe program is Sutty.app/Contents/MacOS/Sutty.\n\nTelnet is read only from -telnet or a telnet:// address. A port number never selects the protocol. The first connection asks you to accept a plaintext warning, which no argument can skip. No login is typed for you.\n\n-C is accepted for compatibility and does not enable compression.\n\nPasswords and private-key passphrases are not accepted as command-line arguments.")
    }

    private static func reason(_ code: String) -> String {
        switch code {
        case "PROFILE": T("프로필 이름을 한 번만 지정하세요. 길이는 1~128자입니다.", "Specify one profile name of 1–128 characters.")
        case "FORWARD": T("-L, -R, -D 형식과 포트 중복을 확인하세요. 최대 16개입니다.", "Check -L, -R or -D syntax, duplicate ports and the 16-rule limit.")
        case "HOSTKEY": T("-hostkey에 SHA256: 형식의 지문을 지정하세요.", "Use a SHA256: fingerprint with -hostkey.")
        case "COMMAND_PATH": T("-m 명령 파일의 로컬 경로를 확인하세요.", "Check the local command file path for -m.")
        case "KEY_PATH": T("-i 개인 키 파일의 로컬 경로를 확인하세요.", "Check the local private key path for -i.")
        case "COMMAND_MODE": T("-T에는 -m이 필요합니다. -m은 -t 또는 포트 전달과 함께 사용할 수 없습니다.", "-T requires -m. Do not combine -m with -t or forwarding.")
        case "AUTH_CONFLICT": T("-agent와 -noagent 또는 -i를 함께 사용할 수 없습니다.", "Do not combine -agent with -noagent or -i.")
        case "PROFILE_CONFLICT": T("프로필 사용 시 사용자 이름을 확인하고 별도 호스트, -m, 포트 전달을 제거하세요.", "Check the profile username and remove any separate host, -m or forwarding.")
        case "INVALID_HOST_REFERENCE": T("--host 뒤에 저장된 이름이나 ID를 1~128자로 입력하세요.", "Supply a saved name or ID of 1–128 characters after --host.")
        case "TELNET_PROFILE": T("Telnet과 저장 세션(-load 또는 @이름)은 함께 지정할 수 없습니다. 둘 중 하나만 남기세요. Telnet은 호스트와 포트를 직접 지정합니다.", "Telnet and a saved session (-load or @name) cannot be combined. Keep only one. Telnet takes the host and port directly.")
        case "TELNET_URI": T("Telnet 주소는 telnet://host[:port]/ 형식만 사용하세요. 사용자 이름, 비밀번호, 경로, ? 및 # 뒤의 값은 제거하세요. IPv6 주소는 대괄호로 감싸세요.", "Use only telnet://host[:port]/. Remove any username, password, path, query or fragment. Put an IPv6 address in brackets.")
        case "SSH_URI": T("SSH 주소는 ssh://user@host:port/ 형식만 사용하세요. 비밀번호, 경로, ? 및 # 뒤의 값은 제거하세요.", "Use only ssh://user@host:port/. Remove any password, path, query or fragment.")
        case "SFTP_FORMAT": T("SFTP 주소 한 개만 전달하세요. 예: sftp://user@host:22/path", "Pass one SFTP URL, e.g. sftp://user@host:22/path")
        case "SFTP_LOGIN": T("SFTP 주소의 @ 앞에는 사용자 이름만 입력하세요. 비밀번호는 제외하세요.", "Use only a username before @ in the SFTP URL. Omit the password.")
        case "SFTP_PATH": T("SFTP 경로의 % 인코딩과 . 또는 .. 경로 요소를 확인하세요.", "Check SFTP path encoding and remove . or .. segments.")
        case "PASSWORD_OPTION": T("외부 앱에서 비밀번호 옵션(-pw 등)과 값을 제거하세요. 비밀번호는 Sutty에서 입력하세요.", "Remove the password option (such as -pw) and its value from the launcher. Enter the password in Sutty.")
        case "UNKNOWN_OPTION": T("지원하지 않는 옵션입니다. 외부 앱의 실행 옵션을 확인하세요. SSH 포트는 대문자 -P를 사용하세요.", "Unsupported option. Check the launcher settings. Use uppercase -P for the SSH port.")
        case "DUPLICATE_OPTION": T("같은 옵션을 한 번만 지정하세요.", "Specify each option only once.")
        case "OPTION_VALUE": T("옵션 뒤에 유효한 값이 필요합니다. 공백이 있는 경로는 따옴표로 감싸세요.", "Supply a valid option value. Quote paths containing spaces.")
        case "INVALID_PORT": T("포트는 1~65535 사이의 정수로 입력하세요.", "Enter a port from 1 to 65535.")
        case "EXTRA_ARGUMENT": T("호스트 뒤에 불필요한 값이 있습니다. 공백과 따옴표를 확인하세요.", "Unexpected extra argument. Check spacing and quotes.")
        case "MISSING_HOST": T("호스트가 필요합니다. 예: -ssh user@host -P 22 또는 -telnet host 23", "Provide a host, e.g. -ssh user@host -P 22 or -telnet host 23")
        case "DUPLICATE_USER": T("user@host와 -l 중 하나로만 사용자를 지정하세요.", "Use either user@host or -l to specify the user.")
        case "INVALID_LOGIN": T("사용자 이름에서 공백과 @, :, / 문자를 제거하세요.", "Remove whitespace and @, : or / from the username.")
        case "INVALID_HOST": T("호스트 이름이나 IP 주소를 확인하세요. SFTP 주소는 sftp://user@host:port/ 형식으로 맨 앞에 하나만 입력하세요.", "Check the hostname or IP. Pass an SFTP address alone, first on the line, as sftp://user@host:port/.")
        default: T("프로필, 인증, 명령 파일 및 포트 전달 옵션의 값과 조합을 확인하세요.", "Check profile, authentication, command file and forwarding options for invalid values or conflicts.")
        }
    }
}
