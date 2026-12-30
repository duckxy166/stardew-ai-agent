using System.Collections.Generic;

namespace StardewMCP.Agent;

/// <summary>
/// What went on in the scenes whose story is in the acting, not in the words: who hides where, who carries whom, what the
/// clothes look like. The script only holds that as numbered sprite frames, so <see cref="CutsceneSights"/> can't tell it.
/// Told as the last thing of a scene, never before it: the farmer must not know a story it has not lived through. Only what
/// happens whatever the farmer answers is here. No game types, so it is tested without the game.
/// </summary>
public static class CutsceneGists
{
    private static readonly Dictionary<string, string> Gists = new()
    {
        // Abigail
        ["2"] = "you took out a small harp and played along with Abigail's flute under the tree by the lake, in the rain",
        ["4"] = "you ran off with Abigail when her father came for her, and the two of you hid in the bushes",
        ["3"] = "what the board spelled was a heart between 'I' and the start of your name. Abigail got shy and sent you out of her room",
        ["901756"] = "bats burst out of the mine shaft, Abigail fled into a corner, shaking, and you ran over to comfort her",
        ["6963327"] = "a monster jumped out of a bush and knocked you down. Abigail killed it with her sword to save you, and it bothers her",
        // Alex
        ["20"] = "Alex threw the ball to you and you missed the catch",
        ["288847"] = "Alex sat crying on the beach and you sat down beside him. While the music box played you pictured his mother with him as a baby",
        ["911526"] = "it was a dinner for two in a private room of the saloon that Alex had set up for you",
        // Elliott
        ["423502"] = "Elliott was playing the piano when you came in, and you listened",
        ["1848481"] = "much of the town had come to the museum to hear Elliott read from his first novel",
        // Harvey
        ["58"] = "the women of the town were doing aerobics in the back room of Pierre's shop, with Caroline leading, and Harvey was among them, trying to keep up",
        ["571102"] = "Harvey had a pilot on his radio when you came into his room, and you watched the plane go by from his window",
        // Sam
        ["44"] = "Sam was playing the guitar and Sebastian the keyboard when you came into Sam's room",
        ["733330"] = "Vincent was playing in the sand and Sam was looking after him",
        ["45"] = "Sam was riding his skateboard along the flower box of Haley and Emily's house when the mayor caught him",
        ["4081148"] = "you rode the bus to the city with Sam and his friends and watched his band play for a crowd",
        ["233104"] = "Sam took you up to his room at night, and you hid in his bed while his mother was at the door",
        // Sebastian
        ["9333219"] = "you shook the bush, the hurt frog jumped out and Sebastian caught it",
        // Shane
        ["3910674"] = "Shane lay among empty beer cans in his room and you woke him with water. Jas heard what he said and ran off crying",
        ["3910975"] = "Shane was drunk at the edge of the cliff in the rain, and you got him to the clinic",
        ["611944"] = "you sat with Shane on the dock by the pond at night and drank a beer with him",
        ["831125"] = "Shane was filming Emily and Clint for a Joja Cola commercial, and you walked by behind them as an extra",
        ["3900074"] = "Shane was painting a sign for the eggs, with his blue chickens around him, and talked to the hen Charlie before he saw you",
        // Emily
        ["471942"] = "it was Emily's dream: she floated above the clouds, chanting, and you turned up in front of her",
        ["463391"] = "Emily waved to the parrots as they flew by, then took the one that hit the window into her arms to nurse it",
        ["2123243"] = "one after the other came out from behind the curtain in new clothes: Shane in black like a goth, Robin in a fine dress with her hair down, Lewis with a hat, a cape and a cane, Abigail in full armour, Clint in a loud shirt, pink shorts and a beret. Then Clint walked in on Emily standing close to you, and left hurt",
        ["2123343"] = "you were camping with Emily, a bear came up to the fire and you both dived into the tent, where one sleeping bag had to do for two",
        // Haley
        ["12"] = "you opened the jar for Haley",
        ["14"] = "Haley climbed onto a cow for the photo, fell off and ended up covered in dirt, laughing",
        ["6184643"] = "Haley stopped on her way home and listened: the children's schoolbooks are falling apart and there is no money for new ones",
        ["6184644"] = "it was a cake walk: people walked in a ring over numbered squares, and whoever stood on a drawn number won a cake. Haley held it to pay for new schoolbooks",
        // Leah
        ["52"] = "you lifted Leah onto your shoulders so that she could reach the fruit",
        // Penny
        ["34"] = "Penny got a letter out of the mailbox that George could not reach from his wheelchair, and he snapped at her for it",
        ["38"] = "you and Penny stood in the warm pool of the spa at night, just the two of you",
        // everyone else
        ["16"] = "you were looking around in Pierre's bedroom and found something he keeps hidden behind the bookcase",
        ["17"] = "you were listening behind the door, and ran off before Abigail could see you",
        ["18"] = "you took the thing George could not reach down from the shelf for him",
        ["101"] = "Clint was hiding in the bushes to watch Emily, and you pushed him to go and ask her out",
        ["502969"] = "it was not raccoons but Linus, looking for food in the bins. Later Gus found him at the saloon's bin and gave him a meal instead of a scolding",
        ["639373"] = "you overheard Lewis and Marnie by the river behind his house: they are a couple and keep it a secret. You gave them a fright, and ran off in the end",
        ["711130"] = "Willy's crabs had got loose all over the floor of the fish shop, and Gus bought the lot",
        ["7771191"] = "Krobus sat at the end of the dock watching the glowing jellyfish. A big sea creature rose out of the water, he climbed onto it and it swam around with him, both of them happy",
        ["8959199"] = "it was a day in Leo's new life: cooking with Linus, school with Penny, fishing with Willy, watching Jas from the bushes, too shy to come out, and home to his treehouse"
    };

    /// <summary>The closing line for a scene, in brackets; null when its words and pictures already tell the story.</summary>
    public static string? Of(string? eventId) =>
        eventId != null && Gists.TryGetValue(eventId, out var gist) ? $"(Looking back: {gist}.)" : null;

    internal static IReadOnlyDictionary<string, string> All => Gists;
}
