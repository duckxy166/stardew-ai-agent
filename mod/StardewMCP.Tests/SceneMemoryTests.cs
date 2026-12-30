using System;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class SceneMemoryTests
{
    private static readonly (string, string)[] NoAnswers = Array.Empty<(string, string)>();

    [Fact]
    public void The_gist_and_the_farmers_own_answers_are_kept() =>
        Assert.Equal("with Penny, George (Penny got the letter out for George; to \"Penny: Were you watching?\" you answered \"You were kind.\"; you answered \"Yes\")",
            SceneMemory.Of("Penny, George", "(Looking back: Penny got the letter out for George.)", new[] { "Penny: Hi" },
                new[] { ("Penny: Were you watching?", "You were kind."), ("", "Yes") }));

    [Fact]
    public void Without_either_a_few_of_its_words_are_kept()
    {
        Assert.Equal("with Kent (\"Kent: Hello.\")", SceneMemory.Of("Kent", null, new[] { "Kent: Hello." }, NoAnswers));
        Assert.Equal("with Kent (\"1\"; \"2\"; \"5\")", SceneMemory.Of("Kent", null, new[] { "1", "2", "3", "4", "5" }, NoAnswers));
    }

    [Fact]
    public void A_scene_without_words_or_people_still_happened()
    {
        Assert.Equal("with Krobus", SceneMemory.Of("Krobus", null, Array.Empty<string>(), NoAnswers));
        Assert.Equal("alone", SceneMemory.Of("", null, Array.Empty<string>(), NoAnswers));
    }

    [Fact]
    public void A_long_line_is_cut() => Assert.InRange(SceneMemory.Of("Sam", null, new[] { new string('x', 900) }, NoAnswers).Length, 100, 140);

    [Fact]
    public void Only_words_count_as_spoken() =>
        Assert.Equal(new[] { "Sam: Hi", "Question: Go?" }, SceneMemory.Spoken(new[] { "(Sam jumps)", "Sam: Hi", "", "Question: Go?", "(You could have answered: \"Yes\")" }));
}
