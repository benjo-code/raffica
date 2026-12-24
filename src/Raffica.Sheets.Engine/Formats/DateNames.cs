using System.Collections.Frozen;
using System.Globalization;

namespace Raffica.Sheets.Engine.Formats;

/// <summary>
/// The names of the months and days in a language as Excel shows them. .NET has others for some languages (Mär for the German Mrz), so the
/// languages here were read from Excel with tools/excel-format-probe.ps1; the first letter of a month (mmmmm) is that of its name in all.
/// </summary>
internal sealed class DateNames
{
    private static readonly DateNames[] s_all =
    [
        new("en=9 en-029=2409 en-AE=4C09 en-AU=C09 en-CA=1009 en-GB=809 en-ID=3809 en-IN=4009 en-MY=4409 en-PH=3409 en-US=409",
            "January|February|March|April|May|June|July|August|September|October|November|December",
            "Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec",
            "Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday",
            "Sun|Mon|Tue|Wed|Thu|Fri|Sat",
            "AM", "PM"),
        new("en-BZ=2809 en-HK=3C09 en-IE=1809 en-JM=2009 en-NZ=1409 en-SG=4809 en-TT=2C09 en-ZA=1C09 en-ZW=3009",
            "January|February|March|April|May|June|July|August|September|October|November|December",
            "Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sept|Oct|Nov|Dec",
            "Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday",
            "Sun|Mon|Tue|Wed|Thu|Fri|Sat",
            "am", "pm"),
        new("de=7 de-DE=407",
            "Januar|Februar|März|April|Mai|Juni|Juli|August|September|Oktober|November|Dezember",
            "Jan|Feb|Mrz|Apr|Mai|Jun|Jul|Aug|Sep|Okt|Nov|Dez",
            "Sonntag|Montag|Dienstag|Mittwoch|Donnerstag|Freitag|Samstag",
            "So|Mo|Di|Mi|Do|Fr|Sa",
            "AM", "PM"),
        new("de-AT=C07",
            "Jänner|Februar|März|April|Mai|Juni|Juli|August|September|Oktober|November|Dezember",
            "Jän|Feb|Mär|Apr|Mai|Jun|Jul|Aug|Sep|Okt|Nov|Dez",
            "Sonntag|Montag|Dienstag|Mittwoch|Donnerstag|Freitag|Samstag",
            "So|Mo|Di|Mi|Do|Fr|Sa",
            "AM", "PM"),
        new("de-CH=807 de-LI=1407 de-LU=1007",
            "Januar|Februar|März|April|Mai|Juni|Juli|August|September|Oktober|November|Dezember",
            "Jan|Feb|Mär|Apr|Mai|Jun|Jul|Aug|Sep|Okt|Nov|Dez",
            "Sonntag|Montag|Dienstag|Mittwoch|Donnerstag|Freitag|Samstag",
            "So|Mo|Di|Mi|Do|Fr|Sa",
            "AM", "PM"),
        new("fr=C fr-029=1C0C fr-BE=80C fr-CA=C0C fr-CD=240C fr-CH=100C fr-CI=300C fr-FR=40C fr-HT=3C0C fr-LU=140C fr-MC=180C fr-ML=340C fr-RE=200C fr-SN=280C",
            "janvier|février|mars|avril|mai|juin|juillet|août|septembre|octobre|novembre|décembre",
            "janv.|févr.|mars|avr.|mai|juin|juil.|août|sept.|oct.|nov.|déc.",
            "dimanche|lundi|mardi|mercredi|jeudi|vendredi|samedi",
            "dim.|lun.|mar.|mer.|jeu.|ven.|sam.",
            "AM", "PM"),
        new("es-ES=C0A es-ES_tradnl=40A",
            "enero|febrero|marzo|abril|mayo|junio|julio|agosto|septiembre|octubre|noviembre|diciembre",
            "ene.|feb.|mar.|abr.|may.|jun.|jul.|ago.|sep.|oct.|nov.|dic.",
            "domingo|lunes|martes|miércoles|jueves|viernes|sábado",
            "do.|lu.|ma.|mi.|ju.|vi.|sá.",
            "AM", "PM"),
        new("es-CO=240A es-DO=1C0A es-GT=100A es-PA=180A",
            "enero|febrero|marzo|abril|mayo|junio|julio|agosto|septiembre|octubre|noviembre|diciembre",
            "ene.|feb.|mar.|abr.|may.|jun.|jul.|ago.|sep.|oct.|nov.|dic.",
            "domingo|lunes|martes|miércoles|jueves|viernes|sábado",
            "dom.|lun.|mar.|mié.|jue.|vie.|sáb.",
            "a.\u00A0m.", "p.\u00A0m."),
        new("es-MX=80A",
            "enero|febrero|marzo|abril|mayo|junio|julio|agosto|septiembre|octubre|noviembre|diciembre",
            "ene.|feb.|mar.|abr.|may.|jun.|jul.|ago.|sep.|oct.|nov.|dic.",
            "domingo|lunes|martes|miércoles|jueves|viernes|sábado",
            "dom.|lun.|mar.|mié.|jue.|vie.|sáb.",
            "a. m.", "p. m."),
        new("it=10 it-CH=810 it-IT=410",
            "gennaio|febbraio|marzo|aprile|maggio|giugno|luglio|agosto|settembre|ottobre|novembre|dicembre",
            "gen|feb|mar|apr|mag|giu|lug|ago|set|ott|nov|dic",
            "domenica|lunedì|martedì|mercoledì|giovedì|venerdì|sabato",
            "dom|lun|mar|mer|gio|ven|sab",
            "AM", "PM"),
        new("nl=13 nl-BE=813 nl-NL=413",
            "januari|februari|maart|april|mei|juni|juli|augustus|september|oktober|november|december",
            "jan|feb|mrt|apr|mei|jun|jul|aug|sep|okt|nov|dec",
            "zondag|maandag|dinsdag|woensdag|donderdag|vrijdag|zaterdag",
            "zo|ma|di|wo|do|vr|za",
            "AM", "PM"),
        new("pt=16 pt-BR=416 pt-PT=816",
            "janeiro|fevereiro|março|abril|maio|junho|julho|agosto|setembro|outubro|novembro|dezembro",
            "jan|fev|mar|abr|mai|jun|jul|ago|set|out|nov|dez",
            "domingo|segunda-feira|terça-feira|quarta-feira|quinta-feira|sexta-feira|sábado",
            "dom|seg|ter|qua|qui|sex|sáb",
            "AM", "PM"),
        new("pl=15 pl-PL=415",
            "styczeń|luty|marzec|kwiecień|maj|czerwiec|lipiec|sierpień|wrzesień|październik|listopad|grudzień",
            "sty|lut|mar|kwi|maj|cze|lip|sie|wrz|paź|lis|gru",
            "niedziela|poniedziałek|wtorek|środa|czwartek|piątek|sobota",
            "niedz.|pon.|wt.|śr.|czw.|pt.|sob.",
            "AM", "PM"),
        new("cs=5 cs-CZ=405",
            "leden|únor|březen|duben|květen|červen|červenec|srpen|září|říjen|listopad|prosinec",
            "I|II|III|IV|V|VI|VII|VIII|IX|X|XI|XII",
            "neděle|pondělí|úterý|středa|čtvrtek|pátek|sobota",
            "ne|po|út|st|čt|pá|so",
            "dop.", "odp."),
        new("da=6 da-DK=406",
            "januar|februar|marts|april|maj|juni|juli|august|september|oktober|november|december",
            "jan|feb|mar|apr|maj|jun|jul|aug|sep|okt|nov|dec",
            "søndag|mandag|tirsdag|onsdag|torsdag|fredag|lørdag",
            "sø|ma|ti|on|to|fr|lø",
            "AM", "PM"),
        new("sv=1D sv-SE=41D",
            "januari|februari|mars|april|maj|juni|juli|augusti|september|oktober|november|december",
            "jan|feb|mar|apr|maj|jun|jul|aug|sep|okt|nov|dec",
            "söndag|måndag|tisdag|onsdag|torsdag|fredag|lördag",
            "sön|mån|tis|ons|tor|fre|lör",
            "AM", "PM"),
        new("nb-NO=414 nb=7C14",
            "januar|februar|mars|april|mai|juni|juli|august|september|oktober|november|desember",
            "jan|feb|mar|apr|mai|jun|jul|aug|sep|okt|nov|des",
            "søndag|mandag|tirsdag|onsdag|torsdag|fredag|lørdag",
            "søn|man|tir|ons|tor|fre|lør",
            "a.m.", "p.m."),
        new("fi=B fi-FI=40B",
            "tammikuu|helmikuu|maaliskuu|huhtikuu|toukokuu|kesäkuu|heinäkuu|elokuu|syyskuu|lokakuu|marraskuu|joulukuu",
            "tammi|helmi|maalis|huhti|touko|kesä|heinä|elo|syys|loka|marras|joulu",
            "sunnuntai|maanantai|tiistai|keskiviikko|torstai|perjantai|lauantai",
            "su|ma|ti|ke|to|pe|la",
            "ap.", "ip."),
        new("hu=E hu-HU=40E",
            "január|február|március|április|május|június|július|augusztus|szeptember|október|november|december",
            "jan.|febr.|márc.|ápr.|máj.|jún.|júl.|aug.|szept.|okt.|nov.|dec.",
            "vasárnap|hétfő|kedd|szerda|csütörtök|péntek|szombat",
            "V|H|K|Sze|Cs|P|Szo",
            "de.", "du."),
        new("tr=1F tr-TR=41F",
            "Ocak|Şubat|Mart|Nisan|Mayıs|Haziran|Temmuz|Ağustos|Eylül|Ekim|Kasım|Aralık",
            "Oca|Şub|Mar|Nis|May|Haz|Tem|Ağu|Eyl|Eki|Kas|Ara",
            "Pazar|Pazartesi|Salı|Çarşamba|Perşembe|Cuma|Cumartesi",
            "Paz|Pzt|Sal|Çar|Per|Cum|Cmt",
            "ÖÖ", "ÖS"),
    ];

    private static readonly FrozenDictionary<int, DateNames> s_byId = s_all
        .SelectMany(names => names.Ids, (names, id) => KeyValuePair.Create(id.Id, names))
        .ToFrozenDictionary();

    private static readonly FrozenDictionary<string, DateNames> s_byTag = s_all
        .SelectMany(names => names.Ids, (names, id) => KeyValuePair.Create(id.Tag, names))
        .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>The names .NET has for the last culture that is not in the table: a sheet asks for the same one again and again.</summary>
    private static Tuple<CultureInfo, DateNames>? s_other;

    private DateNames(string ids, string months, string shortMonths, string days, string shortDays, string morning, string afternoon)
        : this(months.Split('|'), shortMonths.Split('|'), days.Split('|'), shortDays.Split('|'), morning, afternoon)
    {
        Ids = [.. ids.Split(' ').Select(id => id.Split('=')).Select(id => (id[0], int.Parse(id[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)))];
    }

    private DateNames(string[] months, string[] shortMonths, string[] days, string[] shortDays, string morning, string afternoon)
    {
        Months = months;
        ShortMonths = shortMonths;
        Days = days;
        ShortDays = shortDays;
        Morning = morning;
        Afternoon = afternoon;
    }

    public string[] Months { get; }

    public string[] ShortMonths { get; }

    /// <summary>From Sunday on.</summary>
    public string[] Days { get; }

    public string[] ShortDays { get; }

    public string Morning { get; }

    public string Afternoon { get; }

    private (string Tag, int Id)[] Ids { get; } = [];

    /// <summary>The names for a language number of Windows, or null for one that was not read from Excel.</summary>
    public static DateNames? Of(int id) => s_byId.GetValueOrDefault(id);

    /// <summary>The names for a language tag such as en-US, or null for one that was not read from Excel.</summary>
    public static DateNames? Of(string tag) => s_byTag.GetValueOrDefault(tag);

    /// <summary>The names for a code that asks for no language: those .NET has when the culture is not one read from Excel.</summary>
    public static DateNames Of(CultureInfo culture)
    {
        if ((Of(culture.LCID) ?? Of(culture.Parent.LCID)) is { } known)
        {
            return known;
        }

        var other = Volatile.Read(ref s_other);
        if (other is null || !ReferenceEquals(other.Item1, culture))
        {
            var names = GregorianOf(culture);
            other = Tuple.Create(culture, new DateNames(
                names.MonthNames,
                names.AbbreviatedMonthNames,
                names.DayNames,
                names.AbbreviatedDayNames,
                names.AMDesignator is { Length: > 0 } morning ? morning : "AM",
                names.PMDesignator is { Length: > 0 } afternoon ? afternoon : "PM"));
            Volatile.Write(ref s_other, other);
        }

        return other.Item2;
    }

    /// <summary>
    /// The names and patterns of a culture for the Gregorian calendar. Excel shows its dates in every region; .NET has the months of the
    /// Persian or the Islamic year where that is the usual calendar.
    /// </summary>
    public static DateTimeFormatInfo GregorianOf(CultureInfo culture)
    {
        if (culture.DateTimeFormat.Calendar is GregorianCalendar)
        {
            return culture.DateTimeFormat;
        }

        if (culture.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault() is not { } calendar)
        {
            return DateTimeFormatInfo.InvariantInfo;
        }

        var format = (DateTimeFormatInfo)culture.DateTimeFormat.Clone();
        format.Calendar = calendar;
        return format;
    }
}
