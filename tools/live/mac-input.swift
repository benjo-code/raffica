// The input helper of the live pass on macOS (milestone 4.8, tools/live/live-pass.sh): keys, typed text and the window list, through CGEvent.
// It is compiled by the script (swiftc tools/live/mac-input.swift -o <out>/mac-input), so a runner needs nothing but the Xcode command line tools.
//
//   mac-input windows <pid>                   one line "x y w h" per on-screen window of the process (the screen's coordinates, in points)
//   mac-input key <name> [cmd] [shift] [opt]  one key (Escape, Return, Tab, F6, Down, or one letter), with modifiers
//   mac-input type <text>                     types the text
//   mac-input activate <pid>                  brings the application to the front
//
// A modifier is a key event of its own (Command is key code 55, Shift 56, Option 58) and every key event carries the flags itself. AppleScript is not used for
// keys: "keystroke ... using command down" presses Command with key code 0, which is the letter A, so it sends Cmd+A first.
import AppKit
import CoreGraphics
import Foundation

let source = CGEventSource(stateID: .hidSystemState)

func post(_ code: CGKeyCode, down: Bool, flags: CGEventFlags) {
    let event = CGEvent(keyboardEventSource: source, virtualKey: code, keyDown: down)
    event?.flags = flags
    event?.post(tap: .cghidEventTap)
    usleep(25_000)
}

let letterCodes: [String: CGKeyCode] = [
    "a": 0, "s": 1, "d": 2, "f": 3, "h": 4, "g": 5, "z": 6, "x": 7, "c": 8, "v": 9, "b": 11, "q": 12, "w": 13, "e": 14, "r": 15,
    "y": 16, "t": 17, "o": 31, "u": 32, "i": 34, "p": 35, "l": 37, "j": 38, "k": 40, "n": 45, "m": 46,
]

func code(of name: String) -> CGKeyCode? {
    switch name {
    case "Escape": return 53
    case "Return": return 36
    case "Tab": return 48
    case "F6": return 97
    case "Down": return 125
    case "Up": return 126
    default: return letterCodes[name.lowercased()]
    }
}

func pressKey(_ name: String, modifiers: [String]) -> Bool {
    guard let key = code(of: name) else {
        FileHandle.standardError.write(Data("unknown key \(name)\n".utf8))
        return false
    }

    var flags: CGEventFlags = []
    var pressed: [(CGKeyCode, CGEventFlags)] = []
    for modifier in modifiers {
        switch modifier {
        case "cmd": flags.insert(.maskCommand); pressed.append((55, flags))
        case "shift": flags.insert(.maskShift); pressed.append((56, flags))
        case "opt": flags.insert(.maskAlternate); pressed.append((58, flags))
        default: return false
        }

        post(pressed.last!.0, down: true, flags: flags)
    }

    post(key, down: true, flags: flags)
    post(key, down: false, flags: flags)
    for (modifierCode, _) in pressed.reversed() {
        switch modifierCode {
        case 55: flags.remove(.maskCommand)
        case 56: flags.remove(.maskShift)
        default: flags.remove(.maskAlternate)
        }

        post(modifierCode, down: false, flags: flags)
    }

    return true
}

func typeText(_ text: String) {
    for character in text {
        var units = Array(String(character).utf16)
        let down = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: true)
        down?.flags = []
        down?.keyboardSetUnicodeString(stringLength: units.count, unicodeString: &units)
        down?.post(tap: .cghidEventTap)
        let up = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: false)
        up?.flags = []
        up?.keyboardSetUnicodeString(stringLength: units.count, unicodeString: &units)
        up?.post(tap: .cghidEventTap)
        usleep(35_000)
    }
}

func listWindows(pid: Int) {
    let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]] ?? []
    for window in list {
        guard (window[kCGWindowOwnerPID as String] as? Int) == pid,
              let bounds = window[kCGWindowBounds as String] as? [String: Any],
              let rect = CGRect(dictionaryRepresentation: bounds as CFDictionary),
              rect.width >= 40, rect.height >= 20,
              (window[kCGWindowAlpha as String] as? Double ?? 1) > 0
        else { continue }
        print("\(Int(rect.origin.x)) \(Int(rect.origin.y)) \(Int(rect.width)) \(Int(rect.height))")
    }
}

let arguments = CommandLine.arguments
guard arguments.count >= 2 else {
    FileHandle.standardError.write(Data("usage: mac-input windows|key|type|activate ...\n".utf8))
    exit(2)
}

switch arguments[1] {
case "windows":
    listWindows(pid: Int(arguments[2]) ?? 0)
case "key":
    exit(pressKey(arguments[2], modifiers: Array(arguments.dropFirst(3))) ? 0 : 1)
case "type":
    typeText(arguments.dropFirst(2).joined(separator: " "))
case "pointer":
    let at = CGEvent(source: nil)?.location ?? .zero
    print("\(Int(at.x)) \(Int(at.y))")
case "activate":
    NSRunningApplication(processIdentifier: pid_t(arguments[2]) ?? 0)?.activate(options: [.activateIgnoringOtherApps])
default:
    exit(2)
}
