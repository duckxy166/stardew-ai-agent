using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace StardewMCP.Agent;

/// <summary>
/// What a cutscene shows besides its words: who comes and goes, bubbles over heads, special pictures, sounds, music, where it
/// moves to, what the farmer is given. One per scene, fed its commands in order; both a skipped scene (all of them at once,
/// <see cref="CutsceneText"/>) and a playing one (each as the game gets past it, <see cref="StoryWatcher"/>) are seen through it.
/// The AI can't see the screen, so a picture is told in words. Only what the script surely shows is told: plain steps,
/// turns and numbered sprite frames are left out (<see cref="CutsceneGists"/> tells the few whose story hangs on them). No game types, so it is tested without the game.
/// </summary>
public sealed class CutsceneSights
{
    private readonly CutsceneVoice _voice;
    private readonly HashSet<string> _away = new(StringComparer.OrdinalIgnoreCase); // actors put off the map until they come in

    public CutsceneSights(CutsceneVoice voice) => _voice = voice;

    // Character.*Emote in the game: the bubble over a head
    private static readonly Dictionary<string, string> Emotes = new()
    {
        ["8"] = "puzzled", ["12"] = "angry", ["16"] = "surprised", ["20"] = "full of love", ["24"] = "sleepy", ["28"] = "sad",
        ["32"] = "happy", ["36"] = "against it", ["40"] = "lost for words", ["56"] = "humming a tune", ["60"] = "blushing"
    };

    /// <summary>The scene's own drawings ("specificTemporarySprite name"). A name that is not here is left out, not guessed at.</summary>
    private static readonly Dictionary<string, string> Pictures = new(StringComparer.OrdinalIgnoreCase)
    {
        ["heart"] = "A heart floats up", ["swordswipe"] = "A sword swings through the air", ["curtainOpen"] = "The curtain opens", ["curtainClose"] = "The curtain closes",
        ["shanePassedOut"] = "Shane lies passed out on the floor", ["waterShane"] = "Cold water is poured over Shane",
        ["jasGift"] = "A wrapped gift for Jas", ["jasGiftOpen"] = "The gift is opened", ["golemDie"] = "The monster falls",
        ["joshFootball"] = "Alex throws a gridball", ["JoshMom"] = "The image of Alex's mother appears for a moment",
        ["umbrella"] = "Sebastian opens an umbrella over you both", ["elliottBoat"] = "A small rowboat lies by the water",
        ["morrisFlying"] = "Morris is sent flying", ["sauceFire"] = "The sauce catches fire", ["sauceGood"] = "The sauce turns out well",
        ["grandpaSpirit"] = "Grandpa's spirit appears", ["grandpaNight"] = "Night falls around you", ["samTV"] = "The TV is on",
        ["junimoShow"] = "A puppet show about Junimos plays on TV", ["harveyKitchenFlame"] = "Flames rise from the stove",
        ["harveyDinnerSet"] = "The table is set for dinner", ["sebastianFrogHouse"] = "A frog sits in its glass tank", ["frogJump"] = "The frog jumps",
        ["leahTree"] = "A tree with one ripe fruit high up", ["leahPicnic"] = "A picnic is laid out on the grass", ["shaneCliffs"] = "Shane lies at the edge of the cliff",
        ["shaneHospital"] = "Shane lies in a hospital bed", ["springOnionDemo"] = "Vincent holds up a spring onion", ["springOnionPeel"] = "The onion is peeled: bugs crawl inside",
        ["leahPaintingSetup"] = "Leah stands at her easel, painting", ["leahHoldPainting"] = "Leah holds up her painting", ["farmerHoldPainting"] = "You hold up your own painting",
        ["haleyRoomDark"] = "The room is dark", ["EmilyBoomBox"] = "A boom box stands in the room", ["EmilyBoomBoxStart"] = "The boom box plays and Emily dances",
        ["EmilySongBackLights"] = "Coloured lights glow behind Emily", ["EmilyBoomBoxStop"] = "The music stops", ["EmilySleeping"] = "Emily is asleep",
        ["maruBeaker"] = "The beaker falls and its sample spills", ["BoatParrotSquawk"] = "The parrot squawks", ["BoatParrotLeave"] = "The parrot flies away",
        ["parrotHutSquawk"] = "The parrot squawks", ["leahLaptop"] = "A laptop stands on the table", ["abbyOneBat"] = "A bat flies at you", ["abbyManyBats"] = "A swarm of bats comes at you",
        ["maruTelescope"] = "You look through Maru's telescope at the stars", ["linusCampfire"] = "A campfire burns", ["sebastianGarage"] = "Sebastian works on his motorcycle",
        ["sebastianOnBike"] = "Sebastian sits on his motorcycle", ["sebastianRide"] = "You ride behind Sebastian through the night", ["dickGlitter"] = "Something glitters in the water",
        ["sebastianFrog"] = "A small frog hops about", ["LeoLinusCooking"] = "Leo and Linus cook over a fire", ["LeoWillyFishing"] = "Leo and Willy are fishing",
        ["marcelloLand"] = "A hot air balloon lands", ["balloonBirds"] = "Birds fly past the balloon", ["wizardWarp"] = "The Wizard vanishes by magic", ["wizardWarp2"] = "The Wizard vanishes by magic",
        ["witchFlyby"] = "A witch flies by on her broom", ["joshDinner"] = "Dinner is on the table", ["alexDiningDog"] = "The dog begs at the table",
        ["gridballGameTV"] = "A gridball game is on TV", ["dropEgg"] = "The snack falls and breaks on the floor", ["maruElectrocution"] = "An electric shock runs through you",
        ["maruTrapdoor"] = "A trapdoor opens in the floor", ["robot"] = "Maru's robot flies off", ["abbyvideoscreen"] = "Abigail's video game is on the screen",
        ["abbyOuijaCandles"] = "Candles burn around a spirit board", ["abbyOuija"] = "The spirit board is knocked over", ["wizardSewerMagic"] = "The Wizard's magic strikes between them",
        ["WizardPromise"] = "A magic seal glows in the air", ["joshDog"] = "Alex plays with his dog, Dusty", ["joshSteak"] = "Dusty drools over a steak",
        ["samSkate1"] = "Sam skateboards past", ["skateboardFly"] = "The skateboard flies off", ["leahShow"] = "Leah's sculptures stand on show", ["ccCelebration"] = "The town has gathered to celebrate",
        ["jojaCeremony"] = "A Joja ceremony is set up", ["linusLights"] = "The street lights are on", ["parrots1"] = "Parrots fly in", ["parrotSplat"] = "One parrot hits a window",
        ["parrotSlide"] = "The parrot slides down to the ground", ["shaneSaloonCola"] = "Shane plays at the arcade machine, a cola beside him", ["pennyMess"] = "The trailer is a mess",
        ["pennyCook"] = "A pot steams on the stove", ["pamYobaStatue"] = "A small statue of Yoba stands before Pam", ["junimoCage"] = "A small spirit, a Junimo, appears in a cage",
        ["junimoCageGone"] = "The Junimo and its cage vanish", ["farmerForestVision"] = "The forest fills your sight", ["arcaneBook"] = "A book of magic floats in the air",
        ["EmilyCamping"] = "A tent and a campfire at night", ["shakeTent"] = "The tent shakes", ["stopShakeTent"] = "The tent is still again"
    };

    private static readonly Dictionary<string, string> Films = new(StringComparer.OrdinalIgnoreCase)
    {
        ["plane"] = "A plane flies past", ["balloonDepart"] = "The balloon rises into the air", ["haleyCows"] = "Haley takes pictures of you with the cows",
        ["marucomet"] = "A comet crosses the night sky", ["robot"] = "The robot blasts off into space", ["boardGame"] = "A fantasy board game is laid out before you",
        ["AbigailGame"] = "You play Abigail's video game with her"
    };

    private static readonly Dictionary<string, string> Sounds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["doorClose"] = "A door closes", ["dogWhining"] = "A dog whines", ["rooster"] = "A rooster crows", ["parrot_squawk"] = "A parrot squawks", ["seagulls"] = "Seagulls cry",
        ["cameraNoise"] = "A camera clicks", ["busDriveOff"] = "The bus drives off", ["busDoorOpen"] = "The bus door opens", ["Stadium_cheer"] = "The crowd cheers",
        ["keyboardTyping"] = "Keys clatter on a keyboard", ["dropItemInWater"] = "Something drops into the water", ["croak"] = "A frog croaks", ["batScreech"] = "A bat screeches"
    };

    private static readonly Dictionary<string, string> Music = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sadpiano"] = "Sad piano music plays", ["musicboxsong"] = "A music box plays", ["tinymusicbox"] = "A music box plays", ["elliottPiano"] = "Piano music plays", ["samBand"] = "Sam's band plays",
        ["sam_acoustic1"] = "An acoustic guitar plays", ["sam_acoustic2"] = "An acoustic guitar plays", ["AbigailFluteDuet"] = "A flute duet plays", ["EmilyDance"] = "Dance music plays",
        ["wedding"] = "Wedding music plays", ["distantBanjo"] = "A banjo plays in the distance"
    };

    /// <summary>Maps that exist only for a scene.</summary>
    private static readonly Dictionary<string, string> Stages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HarveyBalloon"] = "a balloon high over the valley", ["MarnieBarn"] = "Marnie's barn", ["ElliottSea"] = "the open sea, in a small boat", ["SamShow"] = "Sam's concert",
        ["Stadium"] = "a gridball stadium", ["Darkroom"] = "Haley's dark room", ["EmilyDreamscape"] = "a dream world", ["NightSceneMaruMap"] = "a spot under the night sky",
        ["NightSceneMaruMap2"] = "a spot under the night sky", ["SebastianRide"] = "the road at night", ["SebastianMountain"] = "a hill with the city lights in the distance",
        ["MaruBasement"] = "Maru's basement"
    };

    // Event.DefaultCommands.ItemAboveHead / AwardFestivalPrize: short words for items
    private static readonly Dictionary<string, string> Prizes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pan"] = "(T)Pan", ["hero"] = "(BC)116", ["sculpture"] = "(F)1306", ["samBoombox"] = "(F)1309", ["joja"] = "(BC)117", ["slimeEgg"] = "(O)680",
        ["rod"] = "(T)BambooPole", ["sword"] = "(W)0", ["pot"] = "(BC)62", ["jukebox"] = "(BC)209", ["marniePainting"] = "(F)1802"
    };

    /// <summary>Actors that have no name of their own in the game, only the one in the script.</summary>
    private static readonly Dictionary<string, string> Unnamed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ParrotBoy"] = "the boy", ["SeaMonsterKrobus"] = "the sea creature", ["ClothesTherapyCharacters"] = "the one in new clothes",
        ["LeahEx"] = "Kel", ["robot"] = "the robot", ["golem"] = "the monster", ["PetActor"] = "the animal", ["chicken1"] = "the hen"
    };

    private const string Embrace = "101"; // the farmer's sprite frame for a kiss or a hug; the game's scenes use it for nothing else

    private static readonly Regex PlainName = new(@"^[A-Z][a-z]+( [A-Z][a-z]+)?$");

    /// <summary>What a portrait token says about the face ("$h"): only those that mean the same for every villager.</summary>
    public static string? Face(string? token) => token switch
    {
        "$h" or "$1" => "smiling", "$s" or "$2" => "sad", "$a" => "angry", "$l" => "warmly", _ => null
    };

    /// <summary>Words for an actor whose script name means nothing to a player ("the boy"); null for everyone with a name.</summary>
    public static string? NameFor(string actor) => Unnamed.GetValueOrDefault(actor);

    /// <summary>The scene's third field: who stands where. Off the map means they come in later.</summary>
    public void Setup(string positions)
    {
        var a = CutsceneText.Args(positions);
        for (int i = 0; i + 3 < a.Count; i += 4)
            if (OffMap(a[i + 1], a[i + 2])) _away.Add(a[i].TrimEnd('?'));
    }

    /// <summary>What one command shows, in brackets; null when it shows nothing worth telling.</summary>
    public string? See(string command)
    {
        var a = CutsceneText.Args(command);
        if (a.Count == 0) return null;
        string Arg(int n) => n < a.Count ? a[n] : "";
        switch (a[0].ToLowerInvariant())
        {
            case "emote":
                return Emotes.TryGetValue(Arg(2), out var mood) ? $"({Who(Arg(1))}: {mood})" : null;
            case "jump":
                return Did(Arg(1), "jumps", "jump");
            case "shake":
                return Did(Arg(1), "trembles", "tremble");
            case "warp":
                if (OffMap(Arg(2), Arg(3))) return _away.Add(Arg(1).TrimEnd('?')) ? Did(Arg(1), "leaves", "leave") : null;
                return _away.Remove(Arg(1).TrimEnd('?')) ? Did(Arg(1), "comes in", "come in") : null;
            case "showframe" when (Arg(1) == "farmer" ? Arg(2) : Arg(1)) == Embrace: // "showFrame 101 [flip]" or "showFrame farmer 101 [flip]"
            case "animate" when Arg(1) == "farmer" && a.Skip(5).Contains(Embrace):
                return "(You hold each other close)";
            case "addtemporaryactor":
                return PlainName.IsMatch(Arg(1)) ? $"({_voice.NameOf(Arg(1))} appears)" : null;
            case "specifictemporarysprite":
                return Told(Pictures, Arg(1));
            case "cutscene":
                return Told(Films, Arg(1));
            case "playsound":
                return Told(Sounds, Arg(1));
            case "playmusic":
                return Told(Music, Arg(1));
            case "screenflash":
                return "(A bright flash)";
            case "changelocation":
                return $"(The scene moves to {Arg(1)})";
            case "changetotemporarymap":
                return Stages.TryGetValue(Arg(1), out var stage) ? $"(The scene moves to {stage})" : "(The scene moves to another place)";
            case "farmereat":
                return Item(Arg(1)) is { } food ? $"(You have some {food})" : null;
            case "awardfestivalprize":
                return Item(Prizes.GetValueOrDefault(Arg(1), Arg(1))) is { } prize ? $"(You are given: {prize})" : null;
            case "additem":
                return Item(Arg(1)) is { } item ? $"(You are given: {item})" : null;
            case "removeitem":
                return Item(Arg(1)) is { } gone ? $"(You hand over: {gone})" : null;
            case "addcraftingrecipe" or "addcookingrecipe":
                return $"(You learn how to make: {string.Join(" ", a.Skip(1))})";
            case "addquest":
                return "(There is a new quest in your journal)";
            case "rustykey":
                return "(You are given a rusty key)";
            case "money":
                return int.TryParse(Arg(1), out var gold) && gold != 0 ? $"(You {(gold < 0 ? "pay" : "get")} {Math.Abs(gold)}g)" : null;
            default:
                return null;
        }
    }

    private string Who(string actor) => CutsceneText.Who(actor, _voice);

    private string Did(string actor, string they, string you)
    {
        var who = Who(actor);
        return $"({who} {(who == "You" ? you : they)})";
    }

    private string? Item(string id)
    {
        if (id.Length == 0) return null;
        return _voice.ItemName(id.StartsWith('(') ? id : "(O)" + id) is { Length: > 0 } name ? name : null;
    }

    private static string? Told(Dictionary<string, string> words, string key) => words.TryGetValue(key, out var text) ? $"({text})" : null;

    private static bool OffMap(string x, string y) => (int.TryParse(x, out var i) && i < 0) || (int.TryParse(y, out var j) && j < 0);
}
