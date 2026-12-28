using System.Linq;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>1.3.24: a quality word does not stand in front of a base name that begins with it.</summary>
public class ItemNames1324Tests
{
    private static readonly string[] Languages = { "en", "es", "fr", "hu", "it", "zh" };

    /// <summary>A drop (with its stored base), and a name of the NPC table (no base stored).</summary>
    [Theory]
    [InlineData("Fine Fine Dagger", "Fine Dagger")]
    [InlineData("Enchanted Enchanted Robe", "Enchanted Robe")]
    [InlineData("Blessed Blessed Plate", "Blessed Plate")]
    public void ADoubledQualityWord_IsShownOnce(string stored, string family)
    {
        foreach (var lang in Languages)
        {
            string plain = ItemNames.DisplayIn(lang, family);
            ItemNames.DisplayIn(lang, stored, family).Should().Be(plain, lang);
            ItemNames.DisplayIn(lang, stored).Should().Be(plain, lang);
            ItemNames.DisplayIn(lang, stored + " +4 Dex", family).Should().Be(plain + " +4 Dex", lang);
        }
    }

    [Fact]
    public void TheStoredName_IsNotTouched()
    {
        var item = new Item { Name = "Fine Fine Dagger", Family = "Fine Dagger" };
        ItemNames.Display(item).Should().Be("Fine Dagger");
        item.Name.Should().Be("Fine Fine Dagger");
        LootGenerator.AllNameFormsFor("Fine Dagger", "en").Should().Contain("Fine Fine Dagger");
    }

    /// <summary>Another quality word, a curse and a base without the word keep what stands in front.</summary>
    [Theory]
    [InlineData("Superior Fine Dagger", "Fine Dagger")]
    [InlineData("Cursed Fine Dagger", "Fine Dagger")]
    [InlineData("Fine Dagger", "Dagger")]
    [InlineData("Fine Long Sword", "Long Sword")]
    [InlineData("Enchanted Fine Dagger", "Fine Dagger")]
    public void AnyOtherWordInFront_Stays(string stored, string family)
    {
        ItemNames.DisplayIn("en", stored, family).Should().Be(stored);
        ItemNames.DisplayIn("hu", stored, family).Should().NotBe(ItemNames.DisplayIn("hu", family)).And.NotBe(stored);
    }
}
