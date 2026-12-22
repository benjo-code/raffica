namespace SheetsTestData;

/// <summary>The synthetic firewall export: row i is a pure function of (seed, i), so the 50k export is the first 50,000 rules of the 1M export.</summary>
static class Firewall
{
    public static readonly string[] Header =
    [
        "rule id", "name", "enabled", "action", "source zone", "source address", "destination zone", "destination address",
        "service", "port", "protocol", "schedule", "hit count", "last hit", "created", "comment", "",
    ];

    public static readonly string[] Zones = ["trust", "untrust", "dmz", "guest", "vpn", "mgmt", "iot", "cloud", "lab", "wan"];

    static readonly string[] s_actions = ["allow", "allow", "deny", "deny", "drop", "reject", "allow", "deny"];
    static readonly string[] s_verbs = ["allow", "block", "permit", "deny", "log"];
    static readonly string[] s_nouns = ["web", "dns", "mail", "backup", "vpn", "db", "ntp", "ssh", "print", "voip", "monitoring", "ldap"];
    static readonly string[] s_schedules = ["always", "office-hours", "weekends", "maintenance"];
    static readonly string[] s_protocols = ["tcp", "tcp", "udp", "icmp"];
    static readonly string[] s_rangePorts = ["1-2", "10-12", "8080-8090", "1024-65535", "5000-5010"];
    static readonly (string Port, string Service)[] s_zeroPorts = [("0443", "https"), ("0080", "http"), ("0022", "ssh"), ("0053", "dns")];
    static readonly string[] s_versions = ["1.10", "2.20", "10.10", "1.0.10", "3.4.10", "1.100"];
    static readonly string[] s_formulaTexts = ["=1+1", "=SUM(A1:A3)", "=cmd|'/C calc'!A0", "=\"x\"&\"y\""];
    static readonly string[] s_plusTexts = ["+49 170 5551234", "+1 555 0100", "+44 20 7946 0000"];
    static readonly string[] s_minusTexts = ["-5 dB", "-- temporary --", "-1 (disabled)"];
    static readonly string[] s_atTexts = ["@SUM(A1)", "@admin", "@ops review"];
    static readonly string[] s_umlautNames = ["Büro-Zugang", "Größe Prüfung", "Mitarbeiter Übersicht", "Gäste-Netz Öffentlich", "Außenstelle Straße"];
    static readonly string[] s_emojiNames = ["Guest Wi-Fi 📶", "🔥 hot standby", "Cloud ☁️ sync 🚀", "Backup 💾 nightly"];
    static readonly string[] s_quoteNames = ["Allow \"legacy\" app", "\"Finance\" export", "Block \"test\" hosts"];
    static readonly string[] s_commaNames = ["Web, DMZ access", "Mail, relay and spam", "DNS, NTP, syslog"];
    static readonly string[] s_semicolonNames = ["Backup; nightly", "Print; shared queue", "VoIP; trunk"];
    static readonly string[] s_commentPool =
    [
        "Requested by network team", "Temporary rule, remove after review", "Legacy application", "Approved in change window",
        "Needs review", "Required by audit", "Vendor access", "Monitoring probe",
    ];

    public static string[] Row(long i)
    {
        var g = new Rng(Fnv.Of(Names.Seed, i));
        long n = i + 1;
        var c = new string[16];
        c[0] = i % 997 == 13 ? LongId(g) : n.ToString();
        c[1] = Name(i, n, g);
        c[2] = g.Next(10) == 0 ? "no" : "yes";
        c[3] = g.Pick(s_actions);
        c[4] = g.Pick(Zones);
        c[6] = g.Pick(Zones);
        c[5] = Address(i, g, 7, 11, 13, 17, 19);
        c[7] = Address(i, g, 9, 10, 15, 16, 21);

        // service, port, protocol
        if (i % 23 == 6) { c[8] = "custom-range"; c[9] = g.Pick(s_rangePorts); c[10] = "tcp"; }
        else if (i % 29 == 8) { var (port, svc) = g.Pick(s_zeroPorts); c[8] = svc; c[9] = port; c[10] = "tcp"; }
        else if (i % 31 == 9) { c[8] = "any"; c[9] = "any"; c[10] = "any"; }
        else
        {
            var (port, svc) = g.Next(10) < 6 ? Ports.WellKnown[g.Next(Ports.WellKnown.Length)] : Ports.Table[g.Next(Ports.Table.Length)];
            c[8] = svc; c[9] = port.ToString(); c[10] = g.Pick(s_protocols);
        }
        c[11] = g.Pick(s_schedules);

        // hit count: a fifth of the rules were never hit; a few carry a fractional rate (the only decimal column)
        if (i % 5 == 0) c[12] = "0";
        else
        {
            long r = g.Next(1_000_000);
            long hits = 1 + r * r / 1_000_000;
            c[12] = i % 41 == 3 ? hits + "." + g.Pick(["5", "25", "75"]) : hits.ToString();
        }
        c[13] = c[12] == "0" ? "" : $"2026-{g.Range(1, 12):D2}-{g.Range(1, 28):D2}";
        c[14] = i % 3 == 0 ? $"{g.Range(2018, 2026)}-{g.Range(1, 12):D2}-{g.Range(1, 28):D2}" : $"{g.Range(1, 28):D2}.{g.Range(1, 12):D2}.{g.Range(2018, 2026)}";

        // comment
        if (i % 61 == 4) c[15] = $"Ticket INC-{g.Range(1000, 9999)}\nApproved by operations\nReview {g.Range(2024, 2026)}";
        else if (i % 53 == 7) c[15] = g.Pick(s_versions);
        else if (i % 47 == 10) c[15] = g.Pick(s_formulaTexts);
        else if (i % 43 == 12) c[15] = g.Pick(s_plusTexts);
        else if (i % 37 == 14) c[15] = g.Pick(s_minusTexts);
        else if (i % 59 == 16) c[15] = g.Pick(s_atTexts);
        else c[15] = g.Next(3) == 0 ? g.Pick(s_commentPool) : "";
        return c;
    }

    static string LongId(Rng g)
    {
        int digits = g.Range(16, 19);
        var chars = new char[digits];
        chars[0] = (char)('1' + g.Next(9));
        for (int k = 1; k < digits; k++) chars[k] = (char)('0' + g.Next(10));
        return new string(chars);
    }

    static string Name(long i, long n, Rng g)
    {
        if (i % 211 == 3) return $"{g.Pick(s_commaNames)} {n}";
        if (i % 223 == 5) return $"{g.Pick(s_quoteNames)} {n}";
        if (i % 227 == 7) return $"{g.Pick(s_semicolonNames)} {n}";
        if (i % 229 == 9) return $"{g.Pick(s_umlautNames)} {n}";
        if (i % 233 == 11) return $"{g.Pick(s_emojiNames)} {n}";
        return $"{g.Pick(s_verbs)}-{g.Pick(s_nouns)}-{n}";
    }

    static string Ip(Rng g) => $"{g.Pick(s_firstOctets)}.{g.Range(0, 255)}.{g.Range(0, 255)}.{g.Range(1, 254)}";
    static readonly int[] s_firstOctets = [10, 172, 192, 198, 203];

    static string Address(long i, Rng g, int mSubnet, int mV6, int mRange, int mAny, int mList)
    {
        if (i % mList == 5) return string.Join(", ", Enumerable.Range(0, g.Range(2, 4)).Select(_ => g.Next(3) == 0 ? Subnet(g) : Ip(g)));
        if (i % mAny == 4) return "any";
        if (i % mRange == 3) { int a = g.Range(1, 200); return $"10.{g.Range(0, 255)}.{g.Range(0, 255)}.{a}-10.{g.Range(0, 255)}.{g.Range(0, 255)}.{a + g.Range(1, 50)}"; }
        if (i % mV6 == 2) return $"2001:db8:{g.Next(0x10000):x4}::{g.Next(0x1000):x}";
        if (i % mSubnet == 1) return Subnet(g);
        return Ip(g);
    }

    static string Subnet(Rng g) => $"{g.Pick(s_firstOctets)}.{g.Range(0, 255)}.{g.Range(0, 255)}.0/{g.Pick(s_masks)}";
    static readonly int[] s_masks = [8, 12, 16, 24, 28];

    /// <summary>Header plus <paramref name="count"/> rules, each with the 17th (empty) cell.</summary>
    public static IEnumerable<string[]> Rows(long count, bool header = true)
    {
        if (header) yield return Header;
        for (long i = 0; i < count; i++)
        {
            var r = Row(i);
            var full = new string[17];
            r.CopyTo(full, 0);
            full[16] = "";
            yield return full;
        }
    }
}

/// <summary>The lookup table of about 1,000 ports to service names: well-known ports plus a seeded fill.</summary>
static class Ports
{
    public static readonly (int Port, string Service)[] WellKnown =
    [
        (22, "ssh"), (23, "telnet"), (25, "smtp"), (53, "dns"), (80, "http"), (110, "pop3"), (123, "ntp"), (143, "imap"), (161, "snmp"),
        (389, "ldap"), (443, "https"), (445, "smb"), (514, "syslog"), (587, "submission"), (636, "ldaps"), (993, "imaps"), (995, "pop3s"),
        (1433, "mssql"), (1521, "oracle"), (3306, "mysql"), (3389, "rdp"), (5432, "postgres"), (5900, "vnc"), (8080, "http-alt"), (8443, "https-alt"),
    ];

    public static readonly (int Port, string Service)[] Table = Build();

    static (int, string)[] Build()
    {
        var g = new Rng(Fnv.Hash("sheets-testdata-ports"));
        var map = WellKnown.ToDictionary(x => x.Port, x => x.Service);
        while (map.Count < 1000)
        {
            int p = g.Range(1, 9999);
            map.TryAdd(p, "svc-" + p);
        }
        return map.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value)).ToArray();
    }
}
