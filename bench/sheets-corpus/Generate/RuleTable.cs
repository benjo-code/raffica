using System.Globalization;

namespace SheetsCorpus.Generate;

/// <summary>
/// A made-up firewall export, the kind of table Sheets has to be good at: ids longer than a number can be, ports with leading zeros, texts that look like formulas,
/// two date styles in one column, line breaks and emoji. A rule depends on its number alone, so a short table is the start of a long one.
/// </summary>
internal static class RuleTable
{
    public const int Columns = 16;
    public const int Id = 0;
    public const int Port = 9;
    public const int Hits = 12;

    private static readonly string[] s_actions = ["allow", "allow", "deny", "deny", "drop", "reject", "allow", "deny"];
    private static readonly string[] s_zones = ["trust", "untrust", "dmz", "guest", "vpn", "mgmt", "iot", "cloud", "lab", "wan"];
    private static readonly string[] s_verbs = ["allow", "block", "permit", "deny", "log"];
    private static readonly string[] s_nouns = ["web", "dns", "mail", "backup", "vpn", "db", "ntp", "ssh", "print", "voip", "monitoring", "ldap"];
    private static readonly string[] s_schedules = ["always", "office-hours", "weekends", "maintenance"];
    private static readonly string[] s_protocols = ["tcp", "tcp", "udp", "icmp"];
    private static readonly string[] s_portRanges = ["1-2", "10-12", "8080-8090", "1024-65535", "5000-5010"];
    private static readonly string[] s_fractions = ["5", "25", "75"];
    private static readonly int[] s_firstOctets = [10, 172, 192, 198, 203];
    private static readonly int[] s_masks = [8, 12, 16, 24, 28];

    private static readonly (string Port, string Service)[] s_zeroPorts = [("0443", "https"), ("0080", "http"), ("0022", "ssh"), ("0053", "dns")];

    private static readonly (string Port, string Service)[] s_knownPorts =
    [
        ("22", "ssh"), ("23", "telnet"), ("25", "smtp"), ("53", "dns"), ("80", "http"), ("110", "pop3"), ("123", "ntp"), ("143", "imap"), ("161", "snmp"),
        ("389", "ldap"), ("443", "https"), ("445", "smb"), ("514", "syslog"), ("587", "submission"), ("636", "ldaps"), ("993", "imaps"), ("995", "pop3s"),
        ("1433", "mssql"), ("1521", "oracle"), ("3306", "mysql"), ("3389", "rdp"), ("5432", "postgres"), ("5900", "vnc"), ("8080", "http-alt"), ("8443", "https-alt"),
    ];

    private static readonly (string Port, string Service)[] s_ports = MakePorts();

    // Each kind of name and comment stands in every rule whose number has the given remainder; the first that fits counts.
    private static readonly (int Divisor, int Remainder, string[] Texts)[] s_names =
    [
        (211, 3, ["Web, DMZ access", "Mail, relay and spam", "DNS, NTP, syslog"]),
        (223, 5, ["Allow \"legacy\" app", "\"Finance\" export", "Block \"test\" hosts"]),
        (227, 7, ["Backup; nightly", "Print; shared queue", "VoIP; trunk"]),
        (229, 9, ["Büro-Zugang", "Größe Prüfung", "Mitarbeiter Übersicht", "Gäste-Netz Öffentlich", "Außenstelle Straße"]),
        (233, 11, ["Guest Wi-Fi 📶", "🔥 hot standby", "Cloud ☁️ sync 🚀", "Backup 💾 nightly"]),
    ];

    private static readonly (int Divisor, int Remainder, string[] Texts)[] s_comments =
    [
        (53, 7, ["1.10", "2.20", "10.10", "1.0.10", "3.4.10", "1.100"]),
        (47, 10, ["=1+1", "=SUM(A1:A3)", "=cmd|'/C calc'!A0", "=\"x\"&\"y\""]),
        (43, 12, ["+49 30 23125000", "+1 555 0100", "+44 20 7946 0000"]),
        (37, 14, ["-5 dB", "-- temporary --", "-1 (disabled)"]),
        (59, 16, ["@SUM(A1)", "@admin", "@ops review"]),
    ];

    private static readonly string[] s_plainComments =
    [
        "Requested by network team", "Temporary rule, remove after review", "Legacy application", "Approved in change window",
        "Needs review", "Required by audit", "Vendor access", "Monitoring probe",
    ];

    public static IReadOnlyList<string> Header { get; } =
    [
        "rule id", "name", "enabled", "action", "source zone", "source address", "destination zone", "destination address",
        "service", "port", "protocol", "schedule", "hit count", "last hit", "created", "comment",
    ];

    public static IReadOnlyList<string> Zones => s_zones;

    /// <summary>The 1,000 ports a rule may have as a number, in their order, with their services.</summary>
    public static IReadOnlyList<(string Port, string Service)> Ports => s_ports;

    /// <summary>A rule, the first one with the number 0. The numbers are drawn in a fixed order.</summary>
    public static string[] Row(long index)
    {
        var random = Randomness.For(index);
        var id = index % 997 == 13 ? LongId(random) : Text(index + 1);
        var name = Name(index, random);
        var enabled = random.Next(10) == 0 ? "no" : "yes";
        var action = random.Pick(s_actions);
        var (sourceZone, destinationZone) = (random.Pick(s_zones), random.Pick(s_zones));
        var source = Address(index, random, 7, 11, 13, 17, 19);
        var destination = Address(index, random, 9, 10, 15, 16, 21);
        var (port, service, protocol) = PortOf(index, random);
        var schedule = random.Pick(s_schedules);
        var hits = HitsOf(index, random);
        var lastHit = hits == "0" ? string.Empty : "2026-" + MonthAndDay(random);
        var created = index % 3 == 0
            ? $"{Text(random.Range(2018, 2026))}-{MonthAndDay(random)}"
            : $"{TwoDigits(random.Range(1, 28))}.{TwoDigits(random.Range(1, 12))}.{Text(random.Range(2018, 2026))}";
        var comment = Comment(index, random);
        return [id, name, enabled, action, sourceZone, source, destinationZone, destination, service, port, protocol, schedule, hits, lastHit, created, comment];
    }

    /// <summary>Whether a field is a number in a workbook; every other one stays the text it is.</summary>
    public static bool IsNumber(int column, string text) =>
        column is Id or Port or Hits && text.Length is > 0 and <= 15 && (text[0] != '0' || text.Length == 1) && text.All(c => char.IsAsciiDigit(c) || c == '.');

    private static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);

    private static string TwoDigits(int number) => number.ToString("D2", CultureInfo.InvariantCulture);

    private static string MonthAndDay(Randomness random) => $"{TwoDigits(random.Range(1, 12))}-{TwoDigits(random.Range(1, 28))}";

    private static string LongId(Randomness random)
    {
        var digits = new char[random.Range(16, 19)];
        digits[0] = (char)('1' + random.Next(9));
        for (var i = 1; i < digits.Length; i++)
        {
            digits[i] = (char)('0' + random.Next(10));
        }

        return new string(digits);
    }

    private static string? Special((int Divisor, int Remainder, string[] Texts)[] kinds, long index, Randomness random) =>
        Array.Find(kinds, k => index % k.Divisor == k.Remainder) is { Texts: { } texts } ? random.Pick(texts) : null;

    private static string Name(long index, Randomness random) => Special(s_names, index, random) is { } special
        ? $"{special} {Text(index + 1)}"
        : $"{random.Pick(s_verbs)}-{random.Pick(s_nouns)}-{Text(index + 1)}";

    private static (string Port, string Service, string Protocol) PortOf(long index, Randomness random)
    {
        if (index % 23 == 6)
        {
            return (random.Pick(s_portRanges), "custom-range", "tcp");
        }

        if (index % 29 == 8)
        {
            var (zeroPort, zeroService) = random.Pick(s_zeroPorts);
            return (zeroPort, zeroService, "tcp");
        }

        if (index % 31 == 9)
        {
            return ("any", "any", "any");
        }

        var (port, service) = random.Pick(random.Next(10) < 6 ? s_knownPorts : s_ports);
        return (port, service, random.Pick(s_protocols));
    }

    // A fifth of the rules was never hit; a few have a fraction.
    private static string HitsOf(long index, Randomness random)
    {
        if (index % 5 == 0)
        {
            return "0";
        }

        long root = random.Next(1_000_000);
        var hits = Text(1 + (root * root / 1_000_000));
        return index % 41 == 3 ? hits + "." + random.Pick(s_fractions) : hits;
    }

    private static string Comment(long index, Randomness random)
    {
        if (index % 61 == 4)
        {
            return $"Ticket INC-{Text(random.Range(1000, 9999))}\nApproved by operations\nReview {Text(random.Range(2024, 2026))}";
        }

        return Special(s_comments, index, random) ?? (random.Next(3) == 0 ? random.Pick(s_plainComments) : string.Empty);
    }

    private static string Address(long index, Randomness random, int subnets, int ipv6, int ranges, int any, int lists)
    {
        if (index % lists == 5)
        {
            var items = new string[random.Range(2, 4)];
            for (var i = 0; i < items.Length; i++)
            {
                items[i] = random.Next(3) == 0 ? Subnet(random) : Host(random);
            }

            return string.Join(", ", items);
        }

        if (index % any == 4)
        {
            return "any";
        }

        if (index % ranges == 3)
        {
            var first = random.Range(1, 200);
            return $"10.{Text(random.Range(0, 255))}.{Text(random.Range(0, 255))}.{Text(first)}-10.{Text(random.Range(0, 255))}.{Text(random.Range(0, 255))}.{Text(first + random.Range(1, 50))}";
        }

        if (index % ipv6 == 2)
        {
            return string.Create(CultureInfo.InvariantCulture, $"2001:db8:{random.Next(0x10000):x4}::{random.Next(0x1000):x}");
        }

        return index % subnets == 1 ? Subnet(random) : Host(random);
    }

    private static string Host(Randomness random) =>
        $"{Text(random.Pick(s_firstOctets))}.{Text(random.Range(0, 255))}.{Text(random.Range(0, 255))}.{Text(random.Range(1, 254))}";

    private static string Subnet(Randomness random) =>
        $"{Text(random.Pick(s_firstOctets))}.{Text(random.Range(0, 255))}.{Text(random.Range(0, 255))}.0/{Text(random.Pick(s_masks))}";

    /// <summary>1,000 ports: the known ones and made-up services.</summary>
    private static (string Port, string Service)[] MakePorts()
    {
        var random = Randomness.For("sheets-testdata-ports");
        var services = s_knownPorts.ToDictionary(p => int.Parse(p.Port, CultureInfo.InvariantCulture), p => p.Service);
        while (services.Count < 1000)
        {
            var port = random.Range(1, 9999);
            services.TryAdd(port, "svc-" + Text(port));
        }

        return [.. services.OrderBy(p => p.Key).Select(p => (Text(p.Key), p.Value))];
    }
}
