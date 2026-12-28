using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using UsurperReborn.Tests.Localization;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the letters a menu line shows are the letters the code takes. The code compares with the letters of
/// the English line, so each line of the other five files must show the same ones, whatever word stands beside
/// them. Read from the Localization files and the sources of the tree. A yes or no question may show the yes
/// letter of its own language, since every yes or no reader takes it (GameConfig.IsAffirmative).
/// A line that no source names is left out: no player sees it.
/// </summary>
public class MenuLetters1324Tests
{
    private static readonly string Root = HardcodedTextScannerTests.RepoRoot();

    /// <summary>Lines that may differ, with the reason. A line that no longer differs must leave the list.</summary>
    private static readonly Dictionary<string, string> Excused = new()
    {
        ["main_street.menu_love_st"] = "a short form of the word street, no key",
        ["menu.action.magic_shop"] = "a short form of the word shop, no key",
        ["menu.action.music_shop"] = "a short form of the word shop, no key",
        ["menu.action.love_street"] = "a short form of the word street, no key",
        ["mail.birthday_experience"] = "MailSystem.BirthdayChoice takes the letter this line shows",
        ["mail.birthday_love"] = "MailSystem.BirthdayChoice takes the letter this line shows",
        ["mail.birthday_adopt"] = "MailSystem.BirthdayChoice takes the letter this line shows",
        ["mail.birthday_skip"] = "MailSystem.BirthdayChoice takes the letter this line shows",
        ["mail.birthday_line_experience"] = "in the letter itself; held to mail.birthday_experience below",
        ["mail.birthday_line_love"] = "in the letter itself; held to mail.birthday_love below",
        ["mail.birthday_line_adopt"] = "in the letter itself; held to mail.birthday_adopt below",
        ["mail.birthday_line_skip"] = "in the letter itself; held to mail.birthday_skip below",
    };

    // ---------- reading the files ----------

    private static readonly Dictionary<string, Dictionary<string, string>> Files =
        new[] { "en", "es", "fr", "hu", "it", "zh" }.ToDictionary(l => l, l =>
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "Localization", l + ".json")),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String)
                .ToDictionary(p => p.Name, p => p.Value.GetString()!);
        });

    /// <summary>Every source of the game but the built-in English of the localization system, which names keys no screen asks for. Comment lines are left out: a key or a letter named there is not used.</summary>
    private static readonly Dictionary<string, string> Sources =
        Directory.GetFiles(Path.Combine(Root, "Scripts"), "*.cs", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) != "LocalizationSystem.cs")
            .ToDictionary(f => Path.GetRelativePath(Root, f), f => Regex.Replace(File.ReadAllText(f), @"(?m)^[ \t]*//.*$", ""));

    private static readonly HashSet<string> Named =
        Sources.Values.SelectMany(s => Regex.Matches(s, "\"([\\w.]+)\"").Select(m => m.Groups[1].Value)).ToHashSet();

    private static readonly List<Regex> Built = Sources.Values.SelectMany(BuiltKeys).Distinct().Select(p => new Regex(p)).ToList();

    /// <summary>The patterns of the keys a source builds ($"healer.menu_{suffix}_suffix").</summary>
    private static IEnumerable<string> BuiltKeys(string source)
    {
        for (int at = source.IndexOf("$\"", StringComparison.Ordinal); at >= 0; at = source.IndexOf("$\"", at + 2, StringComparison.Ordinal))
        {
            var pattern = new StringBuilder("^");
            int letters = 0, i = at + 2;
            bool hole = false, key = true;
            for (; i < source.Length && source[i] != '"'; i++)
            {
                if (source[i] == '{')
                {
                    int depth = 1;
                    while (++i < source.Length && source[i] != '\n')
                    {
                        if (source[i] == '{') depth++;
                        if (source[i] == '}' && --depth == 0) break;
                    }
                    pattern.Append(".+");
                    hole = true;
                    continue;
                }
                if (!(char.IsLetterOrDigit(source[i]) || source[i] is '.' or '_')) { key = false; break; }
                if (char.IsLetter(source[i])) letters++;
                pattern.Append(Regex.Escape(source[i].ToString()));
            }
            if (key && hole && letters >= 3) yield return pattern.Append('$').ToString();
        }
    }

    /// <summary>Whether a source names the key, whole, as a numbered one of a named row, or built.</summary>
    private static bool Shown(string key) =>
        Named.Contains(key)
        || (Regex.IsMatch(key, @"[._]\d+$") && Named.Contains(Regex.Replace(key, @"[._]\d+$", "")))
        || Built.Any(b => b.IsMatch(key));

    private static bool Latin(char c) => char.IsLetter(c) && c < '\u2E80';

    /// <summary>
    /// The keys a line shows, in capitals and sorted: "[D]rink", "(S) Estado", "[1] Combat", "(Y/N)", "(P,F,S,R,?)",
    /// "(Y = Igen/N = Nem)", "D. Discoveries", "P - List prisoners". No key: the endings in "MAUDIT(E)", "a(z)" and
    /// "poción(es)", a number in round brackets, and words in brackets ("[ON]", "[ENTER]").
    /// </summary>
    internal static string Letters(string line)
    {
        var found = new List<char>();
        foreach (Match m in Regex.Matches(line, @"[\[(（【]([^\[\]()（）【】]{1,60})[\])）】]"))
        {
            char before = m.Index > 0 ? line[m.Index - 1] : ' ';
            bool square = m.Value[0] is '[' or '【';
            var parts = Regex.Split(m.Groups[1].Value, @"[/,，]|(?<=\w)-(?=\w)").Select(p => p.Split('=')[0].Trim()).ToList();
            if (parts.Any(p => p.Length != 1 || !(Latin(p[0]) || char.IsDigit(p[0]) || "!?<>*".Contains(p[0])))) continue;
            char only = parts[0][0];
            if (parts.Count == 1 && (only == '?' || (char.IsDigit(only) && !square))) continue;
            if (parts.Count == 1 && Latin(before) && (char.IsLower(only) || char.IsUpper(before))) continue;
            if (parts.Count > 1 && !parts.Any(p => Latin(p[0]))) continue;
            found.AddRange(parts.Select(p => char.ToUpperInvariant(p[0])));
        }
        var lead = Regex.Match(line, @"^\s*([A-Z0-9])(?:[.)]| -) ");
        if (lead.Success) found.Add(lead.Groups[1].Value[0]);
        return new string(found.OrderBy(c => c).ToArray());
    }

    private static char YesOf(string lang) => lang switch { "es" or "it" => 'S', "fr" => 'O', "hu" => 'I', _ => 'Y' };

    /// <summary>Whether the line shows the English letters; Y may be the language's own yes, unless the line uses that letter already.</summary>
    private static bool SameLetters(string lang, string english, string shown)
    {
        if (english == shown) return true;
        char yes = YesOf(lang);
        if (!english.Contains('Y') || english.Contains(yes)) return false;
        return new string(english.Remove(english.IndexOf('Y'), 1).Append(yes).OrderBy(c => c).ToArray()) == shown;
    }

    private static List<string> Differing(string lang) =>
        Files["en"].Where(e => Files[lang].ContainsKey(e.Key) && !SameLetters(lang, Letters(e.Value), Letters(Files[lang][e.Key])) && Shown(e.Key))
            .Select(e => e.Key).ToList();

    // ---------- the letters ----------

    [Theory]
    [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void EveryMenuLine_ShowsTheLettersTheCodeTakes(string lang)
    {
        var wrong = Differing(lang).Where(k => !Excused.ContainsKey(k))
            .Select(k => $"{k}: en \"{Files["en"][k]}\", {lang} \"{Files[lang][k]}\"");
        string.Join("\n", wrong).Should().BeEmpty("the code takes the letters of the English line");
    }

    [Fact]
    public void AnExcusedLine_StillDiffers()
    {
        var differing = new[] { "es", "fr", "hu", "it", "zh" }.SelectMany(Differing).ToHashSet();
        Excused.Keys.Where(k => !differing.Contains(k)).Should().BeEmpty("a line that shows the right letters needs no excuse");
        Excused.Should().HaveCount(12);
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void TheBirthdayLetter_NamesTheLettersOfItsMenu(string lang)
    {
        foreach (var gift in new[] { "experience", "love", "adopt", "skip" })
            Letters(Files[lang]["mail.birthday_line_" + gift]).Should().Be(Letters(Files[lang]["mail.birthday_" + gift])).And.HaveLength(1);
        new[] { "experience", "love", "adopt", "skip" }.Select(g => Letters(Files[lang]["mail.birthday_" + g])).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData("[D]rink [G]amble [T]alk", "DGT")]
    [InlineData("[D] Boire [G] Jouer", "DG")]
    [InlineData("a(Y)udarlo, (R)obarlo", "RY")]
    [InlineData("[1] Combat  [A] All", "1A")]
    [InlineData("Are you sure? (Y/N): ", "NY")]
    [InlineData("Biztos? (Y = Igen/N = Nem): ", "NY")]
    [InlineData("Prison walk (P,F,S,R,?)", "?FPRS")]
    [InlineData("（Y/N）【R】", "NRY")]
    [InlineData("  D. Discoveries ({0} found)", "D")]
    [InlineData("P - List prisoners", "P")]
    [InlineData("(H)Életerő", "H")]
    [InlineData("est MAUDIT(E) et ne peut", "")]
    [InlineData("a(z) {0} csapat, A(Z) {0}. NAP", "")]
    [InlineData("poción(es), item(s)", "")]
    [InlineData("How many (0 to cancel)? (5)", "")]
    [InlineData("[ON] [ENTER] [OUI]", "")]
    [InlineData("never to return (?).", "")]
    public void TheReader_FindsKeysAndNothingElse(string line, string letters) => Letters(line).Should().Be(letters);

    [Fact]
    public void TheReader_SeesTheMenusOfTheGame()
    {
        Files["en"].Count(e => Letters(e.Value).Length > 0 && Shown(e.Key)).Should().BeGreaterThan(600);
        Shown("encounter.tavern.shortcut_menu").Should().BeTrue("named whole");
        Shown("healer.menu_heal_suffix").Should().BeTrue("built from a part");
        Shown("ui.next_page").Should().BeFalse("no screen asks for it");
    }

    /// <summary>The English line is the measure, so its own letters are looked up in the file that shows it. By
    /// file, not by method: it finds a letter no code there compares with, not one compared with elsewhere in it.</summary>
    [Fact]
    public void TheEnglishLetters_AreComparedWithInTheFileThatShowsTheLine()
    {
        var byDefault = new Dictionary<string, string>
        {
            ["armor_shop.equip_or_inventory"] = "E", ["weapon_shop.equip_or_inventory"] = "E", // anything but I equips
            ["wilderness.ruins_search_or_leave"] = "L", ["wilderness.traveler_talk_or_leave"] = "L", ["wilderness.shrine_pray_or_leave"] = "L", // any other key leaves
            ["anchor_road.speed_prompt"] = "D", ["prison.vex_menu_leave"] = "L", ["magic_shop.replace_which_ring"] = "L", // the last branch
            ["feature.coat_blade_hint"] = "B", ["ocean.journal_open_key"] = "J", // a hint about another screen
            ["journal.next_first_fight"] = "D", ["journal.next_god"] = "D", ["journal.next_seal"] = "D",
            ["hint.class_combat.cleric"] = "A", ["hint.class_combat.sage"] = "A", ["hint.class_combat.warrior"] = "A",
            ["hint.class_combat.bard"] = "A", ["hint.class_combat.default"] = "A", ["hint.class_combat.attack_only"] = "A",
        };
        var lost = new List<string>();
        foreach (var (key, line) in Files["en"])
        {
            string letters = Letters(line);
            if (letters.Length == 0 || !Named.Contains(key)) continue;
            var users = Sources.Values.Where(s => s.Contains($"\"{key}\"")).ToList();
            foreach (char c in letters.Distinct().Where(c => !"YN?0".Contains(c)))
            {
                if (byDefault.TryGetValue(key, out var known) && known.Contains(c)) continue;
                bool taken = users.Any(s => s.Contains($"\"{c}\"") || s.Contains($"'{c}'") || s.Contains($"\"{char.ToLowerInvariant(c)}\"")
                                            || (char.IsDigit(c) && s.Contains("TryParse")));
                if (!taken) lost.Add($"{key}: {c}");
            }
        }
        lost.Should().BeEmpty();
    }

    // ---------- lines with their keys in the running text ----------

    [Theory]
    [InlineData("ability.menu_sr", "ACX")]
    [InlineData("main_street.achieve_more_prompt", "Q")]
    [InlineData("healer.choose_disease", "CR")]
    public void ALineWithKeysInItsText_NamesThemInEveryLanguage(string key, string letters)
    {
        foreach (var (lang, texts) in Files)
        {
            var alone = Regex.Matches(texts[key], @"(?<![\p{L}])([A-Z])(?![\p{L}])").Select(m => m.Groups[1].Value[0]).Where(c => c < '\u2E80').Distinct().OrderBy(c => c);
            new string(alone.ToArray()).Should().Be(letters, $"{lang}: \"{texts[key]}\"");
        }
    }

    [Fact]
    public void TheAchievementPrompt_OffersNoNumberThatDoesNotGoBack()
    {
        // every input but 1 to 7 shows all achievements; 0 never went back
        foreach (var (lang, texts) in Files) texts["main_street.achieve_select_prompt"].Should().NotContain("0", lang);
    }

    /// <summary>The rows whose letters were set apart from their words, which makes them longer: 79 columns in all six languages.</summary>
    [Fact]
    public void ARowWithItsLettersSetApart_FitsTheScreen()
    {
        var rows = new[]
        {
            "main_street.achieve_categories_visual", "main_street.achieve_categories_visual2", "main_street.achieve_select_prompt", "main_street.achieve_more_prompt",
            "ability.menu_visual", "level_master.training_hint", "castle.court_menu_visual", "castle.guard_menu_text_1", "castle.guard_menu_text_2",
            "castle.fiscal_menu_1", "castle.detect_menu", "castle.scry_menu", "castle.siege_use_claim", "encounter.tavern.shortcut_menu",
            "dungeon.merchant_trade_or_attack", "dungeon.wounded_choice", "dungeon.portal_choice", "dungeon.duelist_choice", "dungeon.fallen_adventurer_choice",
            "dungeon.witch_doctor_prompt", "dungeon.beggar_give_label", "church.marriage_type_prompt", "pantheon.page_format", "pantheon.renounce_confirm_yes",
            "prison_walk.prompt_expert", "sysop_location.log_nav", "sysop_location.npc_nav", "magic_shop.replace_which_ring", "temple.sacrifice_potions_option",
            "bank.rob_confirm", "news.next_page", "wilderness.traveler_buy_or_decline",
        };
        (from key in rows from lang in Files.Keys let width = UsurperRemake.UI.TextWidth.Width(Files[lang][key]) where width > 79 select $"{lang} {key}: {width}")
            .Should().BeEmpty();
    }

    [Theory]
    [InlineData("bank.rob_confirm", "ROB")]
    [InlineData("pantheon.renounce_confirm_yes", "YES")]
    [InlineData("ending.dissolution_confirm", "DISSOLVE")]
    [InlineData("engine.delete_confirm_prompt", "DELETE")]
    [InlineData("engine.delete_alt_confirm", "DELETE")]
    [InlineData("engine.delete_saves_confirm", "DELETE")]
    [InlineData("sysop_location.confirm_delete", "YES")]
    [InlineData("sysop_location.type_reset_game", "RESET GAME")]
    [InlineData("sysop_location.final_confirm", "YES")]
    [InlineData("base.murder_type_confirm", "MURDER")]
    public void AWordToType_IsTheWordTheCodeTakes(string key, string word)
    {
        // the word is read by one comparison in the file that shows the line; the screens behind them are not walked here
        Sources.Values.Where(s => s.Contains($"\"{key}\"")).Should().NotBeEmpty().And.OnlyContain(s => s.Contains($"\"{word}\""));
        foreach (var (lang, texts) in Files) Regex.IsMatch(texts[key], $@"(?<!\p{{Lu}}){word}(?!\p{{Lu}})").Should().BeTrue($"{lang}: \"{texts[key]}\"");
    }

    [Fact]
    public void ACommandInAText_IsTheSameInEveryLanguage()
    {
        static string Commands(string s) =>
            string.Join(" ", Regex.Matches(s, @"(?<![\p{L}\d.}\])/）])/(\p{Ll}{3,})").Select(m => m.Groups[1].Value).Distinct().OrderBy(c => c, StringComparer.Ordinal));
        var lines = Files["en"].Where(e => Commands(e.Value).Length > 0 && Shown(e.Key)).ToList();
        lines.Count.Should().BeGreaterThan(20);
        var wrong = from e in lines from lang in new[] { "es", "fr", "hu", "it", "zh" }
                    where Files[lang].ContainsKey(e.Key) && Commands(Files[lang][e.Key]) != Commands(e.Value)
                    select $"{lang} {e.Key}: \"{Files[lang][e.Key]}\"";
        wrong.Should().BeEmpty();
    }

    // ---------- lines that go on after a letter the code writes ----------

    /// <summary>"[G" from the code and "]ift to spouse" from the file: the text closes, and opens, the brackets as the English does.</summary>
    [Theory]
    [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void ALineThatClosesTheBracketOfTheCode_DoesSoInEveryLanguage(string lang)
    {
        var lines = Files["en"].Where(e => (e.Value.StartsWith("]") || e.Value.TrimEnd().EndsWith("[")) && Shown(e.Key)).ToList();
        lines.Count.Should().BeGreaterThan(15);
        lines.Where(e => Files[lang].ContainsKey(e.Key))
            .Where(e => Files[lang][e.Key].StartsWith("]") != e.Value.StartsWith("]") || Files[lang][e.Key].TrimEnd().EndsWith("[") != e.Value.TrimEnd().EndsWith("["))
            .Select(e => $"{e.Key}: \"{Files[lang][e.Key]}\"").Should().BeEmpty();
    }

    /// <summary>A label that ends in a colon gets none from the code.</summary>
    [Fact]
    public void ALabelWithItsOwnColon_GetsNoSecondOneFromTheCode()
    {
        var doubled = new List<string>();
        int seen = 0;
        foreach (var (file, source) in Sources)
            foreach (Match m in Regex.Matches(source, @"Loc\.Get\(""([\w.]+)""[^{}]*\)(?:\.Trim\(\))?\}\s*[:：]"))
            {
                seen++;
                foreach (var (lang, texts) in Files)
                    if (texts.TryGetValue(m.Groups[1].Value, out var label) && label.TrimEnd().EndsWith(':') | label.TrimEnd().EndsWith('：'))
                        doubled.Add($"{file} {lang} {m.Groups[1].Value}: \"{label}\"");
            }
        seen.Should().BeGreaterThan(200, "the search finds the labels the code puts a colon behind");
        doubled.Should().BeEmpty();
    }
}
