// THROWAWAY (milestone 4.7 print check): posts real keyboard and mouse events on macOS (CGEvent). Usage: ev key <name> [mods] | type <text> | click <x> <y> [mods] | move <x> <y>
// mods: a comma list of cmd, shift, alt, ctrl. The flags are set on the key event itself (a separate Command press with key code 0 sends the letter A).
import Foundation
import CoreGraphics
import ImageIO
import PDFKit

let codes: [String: CGKeyCode] = [
    "a": 0, "s": 1, "d": 2, "f": 3, "h": 4, "g": 5, "z": 6, "x": 7, "c": 8, "v": 9, "b": 11, "q": 12, "w": 13, "e": 14, "r": 15,
    "y": 16, "t": 17, "n": 45, "m": 46, "k": 40, "p": 35, "return": 36, "tab": 48, "space": 49, "delete": 51, "escape": 53,
    "left": 123, "right": 124, "down": 125, "up": 126, "home": 115, "end": 119,
]

func flags(_ s: String) -> CGEventFlags {
    var f = CGEventFlags()
    for m in s.split(separator: ",") {
        switch m {
        case "cmd": f.insert(.maskCommand)
        case "shift": f.insert(.maskShift)
        case "alt": f.insert(.maskAlternate)
        case "ctrl": f.insert(.maskControl)
        default: break
        }
    }
    return f
}

let a = CommandLine.arguments
let src = CGEventSource(stateID: .hidSystemState)
switch a[1] {
case "key":
    guard let code = codes[a[2]] else { fputs("unknown key \(a[2])\n", stderr); exit(2) }
    let f = a.count > 3 ? flags(a[3]) : CGEventFlags()
    for down in [true, false] {
        let e = CGEvent(keyboardEventSource: src, virtualKey: code, keyDown: down)!
        e.flags = f
        e.post(tap: .cghidEventTap)
        usleep(30_000)
    }
case "type":
    for ch in a[2] {
        let u = Array(String(ch).utf16)
        for down in [true, false] {
            let e = CGEvent(keyboardEventSource: src, virtualKey: 0, keyDown: down)!
            e.keyboardSetUnicodeString(stringLength: u.count, unicodeString: u)
            e.flags = []
            e.post(tap: .cghidEventTap)
            usleep(15_000)
        }
        usleep(25_000)
    }
case "click":
    let p = CGPoint(x: Double(a[2])!, y: Double(a[3])!)
    let f = a.count > 4 ? flags(a[4]) : CGEventFlags()
    CGWarpMouseCursorPosition(p)
    usleep(200_000)
    for type in [CGEventType.leftMouseDown, CGEventType.leftMouseUp] {
        let e = CGEvent(mouseEventSource: src, mouseType: type, mouseCursorPosition: p, mouseButton: .left)!
        e.flags = f
        e.post(tap: .cghidEventTap)
        usleep(60_000)
    }
case "move":
    let p = CGPoint(x: Double(a[2])!, y: Double(a[3])!)
    CGWarpMouseCursorPosition(p)
    let e = CGEvent(mouseEventSource: src, mouseType: .mouseMoved, mouseCursorPosition: p, mouseButton: .left)!
    e.post(tap: .cghidEventTap)
case "pdfinfo":
    // pdfinfo <pdf>: what Apple's PDFKit reads (page count, page boxes, the first and last words of each page), and how many PDF headers the file holds.
    let url = URL(fileURLWithPath: a[2])
    let bytes = (try? Data(contentsOf: url)) ?? Data()
    let header = Data("%PDF-".utf8)
    var headers = 0
    var from = bytes.startIndex
    while let r = bytes.range(of: header, in: from..<bytes.endIndex) { headers += 1; from = r.upperBound }
    guard let doc = PDFDocument(url: url) else { print("\(a[2]): PDFKit cannot open it (\(bytes.count) bytes, \(headers) PDF headers)"); exit(1) }
    print("\(url.lastPathComponent): \(doc.pageCount) pages, \(bytes.count) bytes, \(headers) PDF headers")
    for i in 0..<doc.pageCount {
        guard let page = doc.page(at: i) else { continue }
        let box = page.bounds(for: .mediaBox)
        let words = (page.string ?? "").split(whereSeparator: { $0.isWhitespace })
        print(String(format: "  p%d: %.0fx%.0f pt rot %d, %d words | ", i + 1, box.width, box.height, page.rotation, words.count) + words.prefix(5).joined(separator: " ") + " ... " + words.suffix(3).joined(separator: " "))
    }
default:
    fputs("unknown command\n", stderr); exit(2)
}
