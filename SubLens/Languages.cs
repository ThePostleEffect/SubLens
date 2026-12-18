using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SubLens;

internal enum Script { Universal, Latin, Korean, Slavic, Cyrillic, Arabic, Greek, Devanagari, Thai, Tamil, Telugu }

internal record Language(string Name, string Sample, Script Script = Script.Latin)
{
    public override string ToString() => Name;
    public bool RightToLeft => Script == Script.Arabic;
    public static readonly Language Auto = new("Auto-detect", "Hasta mañana.", Script.Universal);
    public static readonly Language[] List = [
        new("Afrikaans", "Sien jou môre."),
        new("Albanian", "Shihemi nesër."),
        new("Arabic", "أراك غدًا.", Script.Arabic),
        new("Azerbaijani", "Sabah görüşərik."),
        new("Basque", "Bihar arte."),
        new("Belarusian", "Да заўтра.", Script.Slavic),
        new("Bosnian", "Vidimo se sutra."),
        new("Bulgarian", "До утре.", Script.Cyrillic),
        new("Catalan", "Fins demà."),
        new("Chinese (Simplified)", "明天见。", Script.Universal),
        new("Chinese (Traditional)", "明天見。", Script.Universal),
        new("Croatian", "Vidimo se sutra."),
        new("Czech", "Uvidíme se zítra."),
        new("Danish", "Vi ses i morgen."),
        new("Dutch", "Tot morgen."),
        new("English", "See you tomorrow."),
        new("Estonian", "Homseni."),
        new("Filipino", "Kita tayo bukas."),
        new("Finnish", "Nähdään huomenna."),
        new("French", "À demain."),
        new("Galician", "Ata mañá."),
        new("German", "Bis morgen."),
        new("Greek", "Τα λέμε αύριο.", Script.Greek),
        new("Hindi", "कल मिलते हैं।", Script.Devanagari),
        new("Hungarian", "Holnap találkozunk."),
        new("Icelandic", "Sjáumst á morgun."),
        new("Indonesian", "Sampai besok."),
        new("Irish", "Feicfidh mé amárach thú."),
        new("Italian", "A domani."),
        new("Japanese", "また明日。", Script.Universal),
        new("Kazakh", "Ертең кездесеміз.", Script.Cyrillic),
        new("Korean", "내일 봐요.", Script.Korean),
        new("Latvian", "Līdz rītdienai."),
        new("Lithuanian", "Iki rytojaus."),
        new("Macedonian", "Се гледаме утре.", Script.Cyrillic),
        new("Malay", "Jumpa esok."),
        new("Marathi", "उद्या भेटूया.", Script.Devanagari),
        new("Mongolian", "Маргааш уулзъя.", Script.Cyrillic),
        new("Nepali", "भोलि भेटौँला।", Script.Devanagari),
        new("Norwegian", "Vi ses i morgen."),
        new("Persian", "فردا می‌بینمت.", Script.Arabic),
        new("Polish", "Do jutra."),
        new("Portuguese", "Até amanhã."),
        new("Romanian", "Pe mâine."),
        new("Russian", "До завтра.", Script.Slavic),
        new("Serbian", "Видимо се сутра.", Script.Cyrillic),
        new("Slovak", "Vidíme sa zajtra."),
        new("Slovenian", "Se vidimo jutri."),
        new("Spanish", "Hasta mañana."),
        new("Swahili", "Tutaonana kesho."),
        new("Swedish", "Vi ses i morgon."),
        new("Tamil", "நாளை சந்திப்போம்.", Script.Tamil),
        new("Telugu", "రేపు కలుద్దాం.", Script.Telugu),
        new("Thai", "แล้วเจอกันพรุ่งนี้", Script.Thai),
        new("Turkish", "Yarın görüşürüz."),
        new("Ukrainian", "До завтра.", Script.Slavic),
        new("Urdu", "کل ملتے ہیں۔", Script.Arabic),
        new("Vietnamese", "Hẹn gặp lại ngày mai."),
        new("Welsh", "Welwn ni chi yfory.")
    ];
    public static Language Find(string name) => List.FirstOrDefault(l => l.Name == name) ?? Auto;
}

internal record Settings(string From = "Auto-detect", string To = "English", int Size = 1)
{
    static readonly string Config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SubLens", "settings.json");
    public static Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(Config));
            if (s != null && Language.Find(s.To) != Language.Auto && s.Size is >= 0 and <= 2)
                return s with { From = Language.Find(s.From).Name };
        }
        catch (Exception) { }
        return new();
    }
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Config)!);
            File.WriteAllText(Config, JsonSerializer.Serialize(this));
        }
        catch (Exception) { } // Preferences are optional on read-only profiles.
    }
}
