using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Reflex.Port.RxCore.Tests
{
    /// EXPANDED CAREER pages' decisions (OpenReflex/CareerExView.cs): the hub's START, CUSTOM's picks, the words.
    public class CareerExViewTests
    {
        static List<CareerExTrack> Pool(int n) =>
            Enumerable.Range(0, n).Select(i => new CareerExTrack { key = "ev:National/N_" + i.ToString("D2"), eventKey = "National/N_" + i.ToString("D2"), name = "N " + i, discipline = CareerExDiscipline.Nationals, activity = "National" }).ToList();

        [Test] public void CareerExViewStartOfFollowsTheSeason()
        {
            Assert.AreEqual(CareerExView.Action.StartSeason, CareerExView.StartOf(null, 5, null, out int r)); Assert.AreEqual(-1, r);
            Assert.AreEqual(CareerExView.Action.NeedsTracks, CareerExView.StartOf(null, 2, null, out _));
            var c = new CareerExChamp { id = "nationals" };
            Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Combined, Pool(4), false));
            Assert.AreEqual(CareerExView.Action.StartRound, CareerExView.StartOf(c, 1, k => true, out r));   // (a running season goes on whatever the pool is now)
            Assert.AreEqual(0, r);
            Assert.AreEqual("START ROUND 1", CareerExView.StartLabel(CareerExView.Action.StartRound, r));
            Assert.AreEqual(CareerExView.Action.SkipRound, CareerExView.StartOf(c, 4, k => k != c.rounds[0].track, out r));
            Assert.AreEqual("SKIP ROUND 1", CareerExView.StartLabel(CareerExView.Action.SkipRound, r));
            for (int i = 0; i < 4; i++) Assert.IsTrue(CareerExRules.Skip(c, i));
            Assert.AreEqual(CareerExView.Action.Waiting, CareerExView.StartOf(c, 4, null, out r));
            Assert.IsTrue(CareerExRules.FinishSeason(c, m => 0, out _));
            Assert.AreEqual(CareerExView.Action.NewSeason, CareerExView.StartOf(c, 4, null, out _));
            Assert.AreEqual(CareerExView.Action.NeedsTracks, CareerExView.StartOf(c, 2, null, out _));
        }

        [Test] public void CareerExViewEditResetsOnlyARacedSeason()
        {
            var c = new CareerExChamp { id = "custom" };
            Assert.IsFalse(CareerExView.EditResetsSeason(c));
            Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Custom, Pool(3), true));
            Assert.IsFalse(CareerExView.EditResetsSeason(c));
            Assert.IsTrue(CareerExRules.Skip(c, 0));
            Assert.IsTrue(CareerExView.EditResetsSeason(c));
        }

        [Test] public void CareerExViewToggleKeepsOrderAndCap()
        {
            var p = new List<string>();
            Assert.IsTrue(CareerExView.Toggle(p, "a")); Assert.IsTrue(CareerExView.Toggle(p, "b")); Assert.IsTrue(CareerExView.Toggle(p, "c"));
            Assert.IsTrue(CareerExView.Toggle(p, "a"));
            CollectionAssert.AreEqual(new[] { "b", "c" }, p);
            for (int i = 0; p.Count < CareerExRules.MaxCustom; i++) CareerExView.Toggle(p, "x" + i);
            Assert.IsFalse(CareerExView.Toggle(p, "one too many"));
            Assert.AreEqual(CareerExRules.MaxCustom, p.Count);
            Assert.IsTrue(CareerExView.Toggle(p, "b"));   // (dropping is always allowed)
        }

        [Test] public void CareerExViewToggleAllPicksThenDrops()
        {
            var p = new List<string> { "b" };
            Assert.AreEqual(2, CareerExView.ToggleAll(p, new[] { "a", "b", "c" }));
            CollectionAssert.AreEqual(new[] { "b", "a", "c" }, p);
            Assert.AreEqual(-3, CareerExView.ToggleAll(p, new[] { "a", "b", "c" }));
            Assert.AreEqual(0, p.Count);
            var many = Enumerable.Range(0, 40).Select(i => "t" + i).ToList();
            Assert.AreEqual(CareerExRules.MaxCustom, CareerExView.ToggleAll(p, many));
            Assert.AreEqual(CareerExRules.MaxCustom, p.Count);
        }

        [Test] public void CareerExViewShuffleKeepsTheTracksAndChangesTheOrder()
        {
            Assert.IsFalse(CareerExView.Shuffle(null, 1));
            var one = new List<string> { "a" };
            Assert.IsFalse(CareerExView.Shuffle(one, 1)); CollectionAssert.AreEqual(new[] { "a" }, one);
            for (uint seed = 0; seed < 200; seed++)
            {
                var two = new List<string> { "a", "b" };
                Assert.IsTrue(CareerExView.Shuffle(two, seed)); CollectionAssert.AreEqual(new[] { "b", "a" }, two);
                var p = new List<string> { "a", "b", "c", "d", "e" };
                Assert.IsTrue(CareerExView.Shuffle(p, seed));
                CollectionAssert.AreEquivalent(new[] { "a", "b", "c", "d", "e" }, p);
                CollectionAssert.AreNotEqual(new[] { "a", "b", "c", "d", "e" }, p);
            }
        }

        [Test] public void CareerExViewSaveBlockedAndWords()
        {
            Assert.AreEqual("PICK AT LEAST 3 TRACKS", CareerExView.SaveBlocked(0, 0));
            Assert.AreEqual("PICK AT LEAST 3 TRACKS (1 MORE)", CareerExView.SaveBlocked(2, 3));
            Assert.IsNull(CareerExView.SaveBlocked(3, 3));
            Assert.IsNull(CareerExView.SaveBlocked(30, 30));
            Assert.AreEqual("AT MOST 30 TRACKS", CareerExView.SaveBlocked(30, 31));
            Assert.AreEqual("1ST", CareerExView.Ordinal(1)); Assert.AreEqual("12TH", CareerExView.Ordinal(12)); Assert.AreEqual("22ND", CareerExView.Ordinal(22)); Assert.AreEqual("-", CareerExView.Ordinal(0));
            Assert.AreEqual("1,250 CR", CareerExView.Credits(1250));
            Assert.AreEqual("NOT STARTED", CareerExView.Progress(null));
            var c = new CareerExChamp { id = "nationals" };
            Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Combined, Pool(4), false));
            Assert.AreEqual("SEASON 1 · ROUND 1/4", CareerExView.Progress(c));
            Assert.IsTrue(CareerExRules.Skip(c, 0));
            Assert.AreEqual("SEASON 1 · ROUND 2/4", CareerExView.Progress(c));
        }
    }
}
