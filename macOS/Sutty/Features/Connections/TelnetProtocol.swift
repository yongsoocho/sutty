/// Telnet framing for one connection (RFC 854, 855, 857, 858, 1073, 1091), with the rules of
/// Sutty for Windows. It has no I/O, so it works for any split of the received bytes. It never
/// asks for anything. It answers each state of an option once, so two sides cannot loop.
struct TelnetProtocol {
    static let longestSubnegotiation = 256

    private enum Byte {
        static let end: UInt8 = 240, begin: UInt8 = 250, will: UInt8 = 251, wont: UInt8 = 252
        static let `do`: UInt8 = 253, dont: UInt8 = 254, command: UInt8 = 255
        static let echo: UInt8 = 1, suppressGoAhead: UInt8 = 3, terminalType: UInt8 = 24, windowSize: UInt8 = 31
        static let carriageReturn: UInt8 = 13, lineFeed: UInt8 = 10
    }

    private enum Mode { case data, command, negotiation(UInt8), subnegotiation, subnegotiationCommand }

    private var mode = Mode.data
    private var local = Set<UInt8>()
    private var remote = Set<UInt8>()
    private var subnegotiation: [UInt8] = []
    private var isTooLong = false
    private var afterReturn = false
    private var size: TerminalSize

    init(size: TerminalSize) { self.size = size }

    /// Splits received bytes into text for the terminal and answers for the server.
    mutating func receive(_ wire: some Sequence<UInt8>) -> (data: [UInt8], replies: [UInt8]) {
        var data: [UInt8] = []
        var replies: [UInt8] = []
        for byte in wire {
            switch mode {
            case .data:
                if byte == Byte.command {
                    mode = .command
                } else if afterReturn, byte == 0 {
                    afterReturn = false // A return and a zero are one plain return.
                } else {
                    afterReturn = byte == Byte.carriageReturn
                    data.append(byte)
                }
            case .command:
                command(byte, &data)
            case .negotiation(let verb):
                negotiate(verb, byte, &replies)
                mode = .data
            case .subnegotiation:
                if byte == Byte.command { mode = .subnegotiationCommand } else { keep(byte) }
            case .subnegotiationCommand:
                if byte == Byte.command {
                    keep(byte)
                    mode = .subnegotiation
                } else if byte == Byte.end {
                    if !isTooLong { answerSubnegotiation(&replies) }
                    mode = .data
                } else {
                    // A server that never ends its block cannot hold the text back.
                    command(byte, &data)
                }
            }
        }
        return (data, replies)
    }

    /// Doubles the command byte, and follows a lone return with a zero as the standard asks.
    static func encode(_ input: [UInt8]) -> [UInt8] {
        var wire: [UInt8] = []
        wire.reserveCapacity(input.count + 8)
        for (index, byte) in input.enumerated() {
            wire.append(byte)
            if byte == Byte.command {
                wire.append(byte)
            } else if byte == Byte.carriageReturn, index + 1 == input.count || input[index + 1] != Byte.lineFeed {
                wire.append(0)
            }
        }
        return wire
    }

    /// The report to send, if the server asked for reports and the size is new.
    mutating func resize(to size: TerminalSize) -> [UInt8] {
        guard size != self.size else { return [] }
        self.size = size
        return local.contains(Byte.windowSize) ? sizeReport : []
    }

    private mutating func command(_ byte: UInt8, _ data: inout [UInt8]) {
        switch byte {
        case Byte.command:
            afterReturn = false
            data.append(byte)
            mode = .data
        case Byte.will, Byte.wont, Byte.do, Byte.dont:
            mode = .negotiation(byte)
        case Byte.begin:
            subnegotiation = []
            isTooLong = false
            mode = .subnegotiation
        default:
            mode = .data
        }
    }

    private mutating func negotiate(_ verb: UInt8, _ option: UInt8, _ replies: inout [UInt8]) {
        func reply(_ verb: UInt8) { replies += [Byte.command, verb, option] }
        switch verb {
        case Byte.will where !remote.contains(option):
            if [Byte.echo, Byte.suppressGoAhead].contains(option) {
                remote.insert(option)
                reply(Byte.do)
            } else {
                reply(Byte.dont)
            }
        case Byte.wont where remote.contains(option):
            remote.remove(option)
            reply(Byte.dont)
        case Byte.do where !local.contains(option):
            if [Byte.suppressGoAhead, Byte.terminalType, Byte.windowSize].contains(option) {
                local.insert(option)
                reply(Byte.will)
                if option == Byte.windowSize { replies += sizeReport }
            } else {
                reply(Byte.wont)
            }
        case Byte.dont where local.contains(option):
            local.remove(option)
            reply(Byte.wont)
        default:
            break
        }
    }

    private mutating func keep(_ byte: UInt8) {
        if subnegotiation.count == Self.longestSubnegotiation { isTooLong = true } else { subnegotiation.append(byte) }
    }

    private func answerSubnegotiation(_ replies: inout [UInt8]) {
        guard subnegotiation == [Byte.terminalType, 1], local.contains(Byte.terminalType) else { return }
        replies += [Byte.command, Byte.begin, Byte.terminalType, 0] + Array("xterm-256color".utf8) + [Byte.command, Byte.end]
    }

    private var sizeReport: [UInt8] {
        let numbers = [size.columns, size.rows].map { UInt16(clamping: $0) }
        let bytes = numbers.flatMap { [UInt8($0 >> 8), UInt8($0 & 0xFF)] }
        return [Byte.command, Byte.begin, Byte.windowSize]
            + bytes.flatMap { $0 == Byte.command ? [$0, $0] : [$0] } + [Byte.command, Byte.end]
    }
}
