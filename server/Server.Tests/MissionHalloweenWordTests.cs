using Resurgence.Server;
using static Resurgence.Server.Tests.Fixtures;

namespace Resurgence.Server.Tests;

/// <summary>#1500: the objective word `Halloween` is met by the event's coats and by an animal the kill rule makes possessed (State.KindOf), so a female the hunt's event possesses meets it.
/// Invented event: the Test Deer (species 1) is possessed with coat 57, normal with coat 0, and any other coat follows the hunt; the event permits the Test Round (52).</summary>
public class MissionHalloweenWordTests : MissionTestBase
{
    static readonly Facts Season = Facts.Parse("""
        {"format": 1, "events": {"halloween_2026": {"title": "Halloween", "missions": [], "items": [], "community": [], "ethical": {"ammo": [52], "species": [1]},
         "coats": {"1": {"possessed": [57], "normal": [0]}}}}}
        """);

    const string Female = "Harvest a Halloween Test Deer.", Dark = "Harvest a Dark Test Deer.", Seen = "Spot a Halloween Test Deer.";

    /// <summary>A hunt, with the event or without it.</summary>
    void Hunt(bool withEvent, string name = "halloween_2026")
    {
        Launch();
        using var con = state.Store.Open(ME);
        con.Exec("UPDATE expeditions SET event = ? WHERE account_id = $a AND id = (SELECT MAX(id) FROM expeditions WHERE account_id = $a)", withEvent ? name : "");
    }

    void Start(Facts? facts = null)
    {
        state = New("halloween.db", Catalogue([Female, Dark, Seen]), facts: facts ?? Season);
        ActivateAll();
    }

    [Fact]
    public void TestAFemaleOfAnEventHuntMeetsHalloweenAndTheSameFemaleOfAHuntWithoutTheEventDoesNot()
    {
        Start();
        Hunt(withEvent: false);
        Hb(Shot(1, gender: 1, texture: 3));
        Hb(Spot(2, gender: 1, texture: 3));
        Assert.Equal("", Completed());
        Hunt(withEvent: true);
        Hb(Spot(3, gender: 1, texture: 3));  // the spot reads the decision for the spotted animal
        Assert.Equal("3", Completed());
        Hb(Shot(4, gender: 1, texture: 3, ammunition: 52));
        Assert.Equal("1,3", Completed());
    }

    [Fact]
    public void TestAnotherKindOfEventDoesNotMakeAnAnimalMeetHalloween()
    {
        Start(Facts.Parse("""{"format": 1, "events": {"spring_2027": {"title": "Spring", "missions": [], "items": [], "community": [], "ethical": {"ammo": [52], "species": [1]}}}}"""));
        Hunt(withEvent: true, "spring_2027");
        Hb(Shot(1, gender: 1, texture: 3, ammunition: 52));  // possessed by the spring event, as the kill rule says
        Hb(Spot(2, gender: 1, texture: 3));
        Assert.Equal("", Completed());
    }

    [Fact]
    public void TestNotHalloweenRefusesAPossessedAnimalAndTakesTheOthers()
    {
        state = New("nothalloween.db", Catalogue(["Harvest a Test Deer not in a Halloween coat."]), facts: Season, rules: Rules(("1/0", "harvest; species: Test Deer; not coat: halloween")));
        ActivateAll();
        Hunt(withEvent: true);
        Hb(Shot(1, gender: 1, texture: 3));  // possessed by the hunt's event, no event coat
        Hb(Shot(2, texture: 57));  // an event coat
        Assert.Equal("", Completed());
        Hunt(withEvent: false);
        Hb(Shot(3, gender: 1, texture: 3));  // the same female, a normal animal here
        Assert.Equal("1", Completed());
    }

    [Fact]
    public void TestAMaleInAHalloweenCoatMeetsItInAnyHuntAndAnotherCoatWordIsNotChanged()
    {
        Start();
        Hunt(withEvent: false);
        Hb(Shot(1, texture: 57));  // the event's coat, in a hunt without the event
        Assert.Equal("1", Completed());
        Hunt(withEvent: true);
        Hb(Shot(2, gender: 1, texture: 3));  // possessed, but not a dark coat
        Hb(Shot(3, texture: 0));  // a normal coat of the species: not possessed, so no Halloween (the objective is done anyway), and not dark
        Assert.Equal("1", Completed());
        Hb(Shot(4, texture: 26));  // dark
        Assert.Equal("1,2", Completed());
    }
}
