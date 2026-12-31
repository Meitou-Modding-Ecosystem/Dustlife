using System.Reflection;
using Dustlife.Game;
using GutenStructure.Localisation;

namespace Dustlife.Tests;

/// <summary>
/// The texts the shared localisation tests can't find in the source (GutenStructure docs/translations.md): the core's war news, kept in a
/// table, and the stolen orders' name and description, written into the data file by tools/make_data_mod.py.
/// </summary>
public sealed class TranslationTests
{
    static IEnumerable<string> Hidden() =>
        Core.Text.English.Values.Append(DustlifeMod.OrdersName).Append(DustlifeMod.OrdersDescription);

    [Fact]
    public void Every_catalogue_holds_the_war_news_and_the_orders()
    {
        foreach (string code in ModText.Languages)
        {
            var catalogue = ModText.Catalogue(code);
            var missing = Hidden().Where(text => !catalogue.ContainsKey(text)).ToList();
            Assert.True(missing.Count == 0, $"{code} lacks {missing.Count}: {string.Join(" | ", missing)}");
        }
    }

    [Fact]
    public void The_war_news_table_keeps_every_key()
    {
        var table = DustlifeText.War();
        foreach (string key in Core.Text.English.Keys) Assert.NotEqual(key, table.Get(key));
    }

    [Fact]
    public void A_translated_sentence_keeps_its_places_filled()
    {
        var german = new Core.Text(Core.Text.English.ToDictionary(kv => kv.Key, kv => ModText.Lookup("de_DE", kv.Value)));
        string said = german.Format("took", ["Shek", "Stack", "Holy Nation"]);
        Assert.Contains("Shek", said);
        Assert.Contains("Stack", said);
        Assert.Contains("Holy Nation", said);
        Assert.NotEqual(Core.Text.English["took"], said);
    }

    [Fact]
    public void The_data_file_writes_the_orders_as_the_data_phase_reads_them()
    {
        string root = typeof(TranslationTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "MeitouRepositoryRoot").Value!;
        string script = File.ReadAllText(Path.Combine(root, "tools", "make_data_mod.py"));
        string joined = string.Concat(System.Text.RegularExpressions.Regex.Matches(script, "\"description\": ((?:\"[^\"]*\"\\s*)+)")[0].Groups[1].Value
            .Split('"').Where((_, i) => i % 2 == 1));

        Assert.Contains($"text(\"{DustlifeMod.OrdersName}\")", script, StringComparison.Ordinal);
        Assert.Equal(DustlifeMod.OrdersDescription, joined);
    }
}
