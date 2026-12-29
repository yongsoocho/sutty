import Foundation
import Testing
@testable import Sutty

/// A server that does not write UTF-8: what arrives is read in its encoding, piece by piece, and what is typed is written in it.
struct EncodingTests {
    private func text(_ bytes: [UInt8]) -> String { String(decoding: bytes, as: UTF8.self) }

    /// "한글" and a color sequence around it, as EUC-KR and CP949 both write it.
    private let korean: [UInt8] = [0x1B, 0x5B, 0x33, 0x31, 0x6D, 0xC7, 0xD1, 0xB1, 0xDB, 0x20, 0x6F, 0x6B, 0x1B, 0x5B, 0x30, 0x6D, 0x0D, 0x0A]

    @Test(arguments: [TerminalEncoding.eucKR, .cp949]) func aCharacterCutInTwoIsReadWhole(_ encoding: TerminalEncoding) {
        let expected = "\u{1B}[31m한글 ok\u{1B}[0m\r\n"
        var whole = TextDecoder(encoding)
        #expect(text(whole.decode(korean[...])) == expected)
        // Wherever the pieces end, also in the middle of a character.
        for cut in 0...korean.count {
            var decoder = TextDecoder(encoding)
            #expect(text(decoder.decode(korean[..<cut]) + decoder.decode(korean[cut...])) == expected, "Cut at \(cut)")
        }
        var bytewise = TextDecoder(encoding)
        #expect(text(korean.flatMap { bytewise.decode([$0][...]) }) == expected)
    }

    @Test func eachEncodingReadsItsOwnText() {
        // 똠 is only in the Korean code page of Windows, and its second byte is the letter c.
        var windows = TextDecoder(.cp949), western = TextDecoder(.latin1), plain = TextDecoder(.utf8)
        #expect(text(windows.decode([0x8C, 0x63, 0xB0, 0xA1][...])) == "똠가")
        #expect(text(western.decode([0x63, 0x61, 0x66, 0xE9, 0x1B, 0x5B, 0x6D][...])) == "caf\u{E9}\u{1B}[m")
        #expect(plain.decode(Array("한글".utf8)[...]) == Array("한글".utf8))
    }

    /// A byte that starts no character must not take a control sequence or a line end with it.
    @Test func whatIsNoCharacterIsMarkedAndTheRestStays() {
        var decoder = TextDecoder(.eucKR)
        #expect(text(decoder.decode([0xB0, 0x1B, 0x5B, 0x6D, 0xB0, 0xA1, 0xFF, 0x0D, 0x0A][...])) == "\u{FFFD}\u{1B}[m가\u{FFFD}\r\n")
        // Half a character, and then the tab gets another encoding: the half is not read on in the new one.
        #expect(decoder.decode([0x61, 0xC7][...]) == [0x61])
        var next = TextDecoder(.latin1)
        #expect(text(next.decode([0xD1][...])) == "Ñ")
    }

    @Test func whatIsTypedIsWrittenAsTheServerReadsIt() {
        #expect(TerminalEncoding.eucKR.encode(Array("한글\r".utf8)) == [0xC7, 0xD1, 0xB1, 0xDB, 0x0D])
        #expect(TerminalEncoding.cp949.encode(Array("똠".utf8)) == [0x8C, 0x63])
        #expect(TerminalEncoding.latin1.encode(Array("caf\u{E9}".utf8)) == [0x63, 0x61, 0x66, 0xE9])
        #expect(TerminalEncoding.utf8.encode(Array("한글".utf8)) == Array("한글".utf8))
        // Keys and control sequences are the same in all of them.
        for encoding in TerminalEncoding.allCases { #expect(encoding.encode([0x1B, 0x5B, 0x41, 0x03, 0x0D]) == [0x1B, 0x5B, 0x41, 0x03, 0x0D]) }
        // A character without a place there is not sent as another one.
        #expect(TerminalEncoding.latin1.encode(Array("rm 한".utf8)) == nil)
        #expect(TerminalEncoding.eucKR.encode(Array("ok 😀".utf8)) == nil)
        #expect(TerminalEncoding.cp949.encode(Array("ok 😀".utf8)) == nil)
        // What is no text, such as an old mouse report, stays as it is.
        #expect(TerminalEncoding.eucKR.encode([0x1B, 0x5B, 0x4D, 0x20, 0xFF, 0xC1]) == [0x1B, 0x5B, 0x4D, 0x20, 0xFF, 0xC1])
    }

    /// A new tab to a server has the encoding of the settings. Changing one tab changes neither another tab nor the settings.
    @MainActor @Test func aTabStartsWithTheEncodingOfTheSettings() throws {
        let before = SettingsStore.shared.current.terminalEncoding
        defer { SettingsStore.shared.change { $0.terminalEncoding = before } }
        let server = try #require(Endpoint(host: "127.0.0.1", port: 1))
        SettingsStore.shared.change { $0.terminalEncoding = "EUC-KR" }
        let first = TerminalSession(.telnet(server))
        let second = TerminalSession(.ssh(SSHRequest(target: SSHTarget(login: SSHLogin(endpoint: server, user: "u", method: .agent)))))
        let local = TerminalSession(.local)
        #expect(first.encoding == .eucKR && second.encoding == .eucKR && first.hasEncoding && second.hasEncoding)
        #expect(local.encoding == .utf8 && !local.hasEncoding, "A shell of this Mac writes UTF-8")
        first.encoding = .cp949
        #expect(second.encoding == .eucKR && SettingsStore.shared.current.terminalEncoding == "EUC-KR")
        // The setting is for tabs that open from now on.
        SettingsStore.shared.change { $0.terminalEncoding = "ISO-8859-1" }
        #expect(first.encoding == .cp949 && second.encoding == .eucKR && TerminalSession(.telnet(server)).encoding == .latin1)
    }

    @Test func theSettingKeepsOnlyAnEncodingThatExists() {
        #expect(AppSettings().terminalEncoding == "UTF-8")
        #expect(AppSettings.read(Data("{}".utf8))?.terminalEncoding == "UTF-8", "A file from before the setting")
        #expect(AppSettings.read(Data(#"{"TerminalEncoding":"euc-kr"}"#.utf8))?.terminalEncoding == "EUC-KR")
        #expect(AppSettings.read(Data(#"{"TerminalEncoding":"KOI8-R"}"#.utf8))?.terminalEncoding == "UTF-8")
    }
}
