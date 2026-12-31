using System.Globalization;

namespace Raffica.Write.Docx;

/// <summary>The language of the text of a new document: it decides the words Write puts into it (the label of a caption) and what proofing will check it against.</summary>
public enum BlankLanguage
{
    English,
    German,
}

/// <summary>The language a new document starts with: that of the interface, German or else English.</summary>
public static class BlankLanguages
{
    public static BlankLanguage For(CultureInfo ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        return ui.TwoLetterISOLanguageName == "de" ? BlankLanguage.German : BlankLanguage.English;
    }
}
