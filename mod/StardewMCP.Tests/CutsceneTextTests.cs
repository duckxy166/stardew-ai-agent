using System;
using System.Collections.Generic;
using System.Linq;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class CutsceneTextTests
{
    private static readonly Dictionary<string, string[]> Scripts = new()
    {
        ["Town/later"] = new[] { "speak Robin \"See you!\"", "end" },
        ["Temp/show"] = new[] { "speak Sam \"One, two...\"" },
    };

    private static CutsceneVoice Voice(params string[] chosen) => new(
        id => id == "Robin" ? "โรบิน" : id,
        text => text == "Strings\\Events:Hello" ? "Hello from the string file" : text,
        text => text.Replace("@", "ส้ม"),
        (map, key) => Scripts.GetValueOrDefault($"{map}/{key}"),
        chosen.Contains,
        id => id == "(O)184" ? "Milk" : id == "(T)Pan" ? "Copper Pan" : "");

    private static List<string> Lines(params string[] commands) => CutsceneText.Lines(commands, "Town", Voice());

    [Fact]
    public void Words_feelings_and_messages_are_told_in_order_and_staging_is_not()
    {
        var lines = Lines("none", "64 15", "farmer 64 16 2 Robin 65 16 3", "skippable", "pause 500",
            "speak Robin \"Hi, @!$h#$b#You must be \\\"the farmer\\\".$8\"", "emote farmer 8", "emote Robin 32 true", "move Robin 1 0 2",
            "textAboveHead Robin \"Hmm\"", "message \"The door creaks.^It is cold.\"", "speak Robin \"Strings\\Events:Hello\"", "end");
        Assert.Equal(new[]
        {
            "โรบิน: Hi, ส้ม! (smiling) You must be \"the farmer\".", "(You: puzzled)", "(โรบิน: happy)", "โรบิน: Hmm", "The door creaks. It is cold.",
            "โรบิน: Hello from the string file"
        }, lines);
    }

    [Fact]
    public void A_question_is_told_with_its_answers_and_without_their_replies()
    {
        var lines = Lines("speak Robin \"$q 50 null#Can you keep a secret?$s#$r 50 70 yes#Sure.#$r 50 -500 no#No way!\"",
            "speak Robin \"$y 'Is it wrong?_Yes._How rude.$a_No._Thanks!#$b#You are kind.'\"",
            "question fork1 \"#Stay.#Leave.\"",
            "quickQuestion What now?#Fight#Run(break)speak Robin \"You fight\"(break)speak Robin \"You run\"");
        Assert.Equal("โรบิน: Can you keep a secret? (sad)", lines[0]);
        Assert.StartsWith("(You could have answered: \"Sure.\" / \"No way!\".", lines[1]);
        Assert.Equal("โรบิน: Is it wrong?", lines[2]);
        Assert.StartsWith("(You could have answered: \"Yes.\" / \"No.\".", lines[3]);
        Assert.StartsWith("(You could have answered: \"Stay.\" / \"Leave.\".", lines[4]);
        Assert.Equal("Question: What now?", lines[5]);
        Assert.Equal(7, lines.Count);
        Assert.DoesNotContain(lines, l => l.Contains("rude") || l.Contains("kind") || l.Contains("You fight"));
    }

    [Fact]
    public void The_story_goes_on_in_the_script_it_switches_to()
    {
        Assert.Equal(new[] { "โรบิน: Come.", "โรบิน: See you!" }, Lines("speak Robin \"Come.\"", "switchEvent later", "speak Robin \"Never said\""));
        Assert.Equal(new[] { "(The scene moves to another place)", "Sam: One, two..." }, Lines("changeToTemporaryMap Concert", "switchEvent show"));
        var fork = new[] { "fork metRobin later", "speak Robin \"Who are you?\"" };
        Assert.Equal(new[] { "โรบิน: Who are you?" }, CutsceneText.Lines(fork, "Town", Voice()));
        Assert.Equal(new[] { "โรบิน: See you!" }, CutsceneText.Lines(fork, "Town", Voice("metRobin")));
        Assert.Equal(new[] { "โรบิน: Who are you?" }, Lines("fork later", "speak Robin \"Who are you?\"")); // waits for an answer given in the scene
    }

    [Fact]
    public void A_line_that_depends_on_an_old_answer_follows_it()
    {
        var line = new[] { "speak Robin \"$p 72#You lied to me.|$p 73#Thanks for the truth.|Hello.\"" };
        Assert.Equal(new[] { "โรบิน: Hello." }, CutsceneText.Lines(line, "Town", Voice()));
        Assert.Equal(new[] { "โรบิน: You lied to me." }, CutsceneText.Lines(line, "Town", Voice("72")));
        Assert.Equal(new[] { "โรบิน: Thanks for the truth." }, CutsceneText.Lines(line, "Town", Voice("73")));
    }

    [Fact]
    public void What_the_scene_shows_is_told_in_brackets()
    {
        var lines = Lines("none", "64 15", "farmer 64 16 2 Robin -100 -100 2",
            "warp Robin 3 4", "jump farmer", "shake Robin 500", "shake Robin 500", "showFrame Robin 20", "faceDirection Robin 1",
            "specificTemporarySprite elliottBoat", "specificTemporarySprite someModsPicture", "playSound doorClose", "playSound coin", "playMusic sadpiano",
            "changeToTemporaryMap HarveyBalloon", "farmerEat 184", "awardFestivalPrize pan", "awardFestivalPrize unknownThing", "addCraftingRecipe Garden Pot", "addQuest 24",
            "money -5000", "cutscene plane", "warp Robin -100 -100", "warp Robin -200 -200", "addTemporaryActor Bear 32 32 1 1 0", "addTemporaryActor robot 35 42 1 1 0");
        Assert.Equal(new[]
        {
            "(โรบิน comes in)", "(You jump)", "(โรบิน trembles)", "(A small rowboat lies by the water)", "(A door closes)", "(Sad piano music plays)",
            "(The scene moves to a balloon high over the valley)", "(You have some Milk)", "(You are given: Copper Pan)", "(You learn how to make: Garden Pot)",
            "(There is a new quest in your journal)", "(You pay 5000g)", "(A plane flies past)", "(โรบิน leaves)", "(Bear appears)"
        }, lines);
    }

    [Fact]
    public void An_embrace_is_told_and_other_frames_are_not()
    {
        Assert.Equal(new[] { "(You hold each other close)" }, Lines("showFrame 101"));
        Assert.Equal(new[] { "(You hold each other close)" }, Lines("showFrame farmer 101"));
        Assert.Equal(new[] { "(You hold each other close)" }, Lines("animate farmer true true 100 101"));
        Assert.Equal(new[] { "(You hold each other close)" }, Lines("showFrame farmer 101 true"));
        Assert.Empty(Lines("showFrame 98", "showFrame Robin 101", "showFrame Robin 101 true", "animate farmer false true 101 98 99", "animate Robin false true 100 101"));
    }

    [Fact]
    public void An_actor_without_a_name_is_told_in_words()
    {
        Assert.Equal(new[] { "The boy: Hey.", "(The sea creature: full of love)", "(โรบิน jumps)" },
            Lines("speak ParrotBoy \"Hey.\"", "emote SeaMonsterKrobus 20", "jump Robin"));
        Assert.Equal(new[] { "the boy" }, CutsceneText.People(new[] { "none", "1 1", "farmer 1 1 1 ParrotBoy 2 2 2" }, Voice()));
    }

    [Fact]
    public void A_scene_played_out_in_gestures_has_a_closing_line()
    {
        Assert.StartsWith("(Looking back: Krobus sat", CutsceneGists.Of("7771191"));
        Assert.Null(CutsceneGists.Of("60367"));
        Assert.Null(CutsceneGists.Of(null));
        Assert.All(CutsceneGists.All, g =>
        {
            Assert.Matches("^[0-9]+$", g.Key);
            Assert.InRange(g.Value.Length, 20, 400);
            Assert.False(g.Value.EndsWith('.'), g.Key); // Of adds it
        });
    }

    [Fact]
    public void A_script_that_switches_to_itself_ends()
    {
        var voice = Voice() with { Script = (_, _) => new[] { "speak Robin \"Again\"", "switchEvent loop" } };
        Assert.InRange(CutsceneText.Lines(new[] { "switchEvent loop" }, "Town", voice).Count, 1, CutsceneText.MaxLines);
    }

    [Fact]
    public void The_scene_names_its_place_and_people()
    {
        var people = CutsceneText.People(new[] { "none", "64 15", "farmer 64 16 2 Robin 65 16 3 Lewis? 1 1 1", "end" }, Voice());
        Assert.Equal(new[] { "โรบิน", "Lewis" }, people);
        var told = CutsceneText.Told("Farm", people, new[] { "โรบิน: Hi" });
        Assert.StartsWith("A scene took place in front of you at Farm, with โรบิน, Lewis.", told);
        Assert.EndsWith("\n      โรบิน: Hi", told);
        Assert.StartsWith("A scene takes place in front of you at Farm, with โรบิน, Lewis. You are in it", CutsceneText.Told("Farm", people, new[] { "โรบิน: Hi" }, goesOn: true));
        Assert.Contains("Nobody said a word", CutsceneText.Told("Farm", people, Array.Empty<string>()));
        Assert.Equal("", CutsceneText.Told("Farm", Array.Empty<string>(), Array.Empty<string>()));
        Assert.Empty(CutsceneText.People(new[] { "none" }, Voice()));
    }

    [Fact]
    public void AFaceMayComeBackAfterAnotherOne_ARepeatedTrembleMayNot()
    {
        var lines = new System.Collections.Generic.List<string>();
        foreach (var seen in new[] { "(Robin: happy)", "(Robin: sad)", "(Robin: happy)", "(Robin: happy)" }) CutsceneText.AddSight(lines, seen);
        Assert.Equal(new[] { "(Robin: happy)", "(Robin: sad)", "(Robin: happy)" }, lines);

        lines.Clear();
        foreach (var seen in new[] { "(The ground trembles)", "(A loud crash)", "(The ground trembles)" }) CutsceneText.AddSight(lines, seen);
        Assert.Equal(new[] { "(The ground trembles)", "(A loud crash)" }, lines);
    }
}
