import Foundation

/// How a server writes its text. The terminal and everything else in Sutty read UTF-8, so the text of a server
/// that writes otherwise is turned into UTF-8 as it arrives, and what is typed is turned back.
enum TerminalEncoding: String, CaseIterable, Sendable {
    case utf8 = "UTF-8", eucKR = "EUC-KR", cp949 = "CP949", latin1 = "ISO-8859-1"

    /// The one of the settings, which a new tab starts with.
    @MainActor static var standard: TerminalEncoding { TerminalEncoding(rawValue: SettingsStore.shared.current.terminalEncoding) ?? .utf8 }

    fileprivate var text: String.Encoding {
        switch self {
        case .utf8: .utf8
        case .latin1: .isoLatin1
        // The numbers Core Foundation has for EUC-KR and for the Korean code page 949.
        case .eucKR: String.Encoding(rawValue: CFStringConvertEncodingToNSStringEncoding(0x0940))
        case .cp949: String.Encoding(rawValue: CFStringConvertEncodingToNSStringEncoding(0x0422))
        }
    }

    /// What was typed or pasted, as the server reads it. Nil if a character has no place in this encoding: another
    /// character in its place would make another command of it.
    func encode(_ data: [UInt8]) -> [UInt8]? {
        // Keys and control sequences are ASCII, which is the same in all of these. What is no text stays as it is.
        guard self != .utf8, data.contains(where: { $0 >= 0x80 }), let string = String(data: Data(data), encoding: .utf8) else { return data }
        return string.data(using: text, allowLossyConversion: false).map { [UInt8]($0) }
    }
}

extension TerminalEncoding {
    /// Why a command was not sent. In the place of a character that the server cannot read, another one would make another command.
    @MainActor var refusal: String {
        T("\(rawValue) 인코딩으로 쓸 수 없는 문자가 있어 보내지 않았습니다.", "Not sent: it has characters that \(rawValue) cannot write.")
    }

    /// All of a text that has arrived whole.
    func decode(_ data: Data) -> String {
        guard self != .utf8 else { return String(decoding: data, as: UTF8.self) }
        var decoder = TextDecoder(self)
        return String(decoding: decoder.decode([UInt8](data)[...]) + decoder.finish(), as: UTF8.self)
    }
}

/// Reads the text of a server piece by piece, as it arrives. A character can be cut in two between pieces.
struct TextDecoder {
    let encoding: TerminalEncoding
    /// The first half of a Korean character whose second half has not arrived.
    private var half: UInt8?
    private static let unknown: [UInt8] = [0xEF, 0xBF, 0xBD]

    init(_ encoding: TerminalEncoding) { self.encoding = encoding }

    /// Nothing more comes. Half a character that is left is none.
    mutating func finish() -> [UInt8] {
        defer { half = nil }
        return half == nil ? [] : Self.unknown
    }

    /// The same text as UTF-8. Control sequences are ASCII and pass as they are.
    mutating func decode(_ bytes: ArraySlice<UInt8>) -> [UInt8] {
        switch encoding {
        case .utf8: return Array(bytes)
        case .latin1:
            var result: [UInt8] = []
            result.reserveCapacity(bytes.count)
            for byte in bytes {
                if byte < 0x80 { result.append(byte) } else { result += [0xC0 | byte >> 6, 0x80 | byte & 0x3F] }
            }
            return result
        case .eucKR, .cp949:
            var input: [UInt8] = half.map { [$0] } ?? []
            input += bytes
            half = nil
            // All at once when every character is whole and known, but for the last one that may be cut.
            var index = 0, end = input.count
            while index < input.count {
                if input[index] < 0x80 { index += 1 } else if index + 1 < input.count { index += 2 } else {
                    end = index
                    index += 1
                }
            }
            // Nothing but the first half of a character.
            guard end > 0 else {
                half = input.first
                return []
            }
            if let text = String(data: Data(input[..<end]), encoding: encoding.text) {
                if end < input.count { half = input[end] }
                return Array(text.utf8)
            }
            return oneByOne(input)
        }
    }

    /// Something in it is no character of this encoding. Only that is marked, and what follows it is read again from there.
    private mutating func oneByOne(_ input: [UInt8]) -> [UInt8] {
        var result: [UInt8] = [], index = 0
        result.reserveCapacity(input.count * 2)
        while index < input.count {
            let byte = input[index]
            if byte < 0x80 {
                result.append(byte)
                index += 1
            } else if index + 1 == input.count {
                half = byte
                index += 1
            } else if let text = String(data: Data(input[index...index + 1]), encoding: encoding.text) {
                result += Array(text.utf8)
                index += 2
            } else {
                result += Self.unknown
                index += 1
            }
        }
        return result
    }
}
