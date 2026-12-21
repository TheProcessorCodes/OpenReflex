using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Reflex.Port.RxCore.Tests
{
    /// EXPANDED CAREER rules (OpenReflex/CareerExModel.cs): season picks, seats, standings, medals.
    public class CareerExRulesTests
    {
        static List<CareerExTrack> Pool(int n, CareerExDiscipline d = CareerExDiscipline.Supercross) =>
            Enumerable.Range(0, n).Select(i => new CareerExTrack { key = "ev:Supercross/SX_" + i.ToString("D2"), eventKey = "Supercross/SX_" + i.ToString("D2"), name = "SX " + i, game = CareerExGame.Reflex, discipline = d, activity = "Supercross" }).ToList();

        static CareerExChamp Running(int rounds)
        {
            var c = new CareerExChamp { id = "supercross" };
            Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Combined, Pool(rounds), false));
            return c;
        }
        static CareerExRow You(int pos) => new CareerExRow { name = "Me", you = true, position = pos };
        static CareerExRow Ai(string name, int pos) => new CareerExRow { name = name, position = pos };
        static void Record(CareerExChamp c, int round, params CareerExRow[] rows)
        {
            c.rounds[round].raw = rows; c.rounds[round].status = CareerExRules.Recorded;
            Assert.IsTrue(CareerExRules.Settle(c, round, CareerExRules.DefaultPointsOf));
        }
        static CareerExSeat Seat(CareerExChamp c, string name) => c.seats.Single(s => !s.you && s.name == name);

        // ---- SelectSeason

        [Test] public void CareerExSelectSeasonIsDeterministic()
        {
            var pool = Pool(23);
            var a = CareerExRules.SelectSeason(pool, 1234u, 1, false).Select(t => t.key).ToList();
            var shuffled = pool.AsEnumerable().Reverse().ToList();   // the pool's order does not matter: it is sorted by key first
            CollectionAssert.AreEqual(a, CareerExRules.SelectSeason(shuffled, 1234u, 1, false).Select(t => t.key).ToList());
            CollectionAssert.AreNotEqual(a, CareerExRules.SelectSeason(pool, 99u, 1, false).Select(t => t.key).ToList());
        }

        [Test] public void CareerExSelectSeasonCapsAtTen()
        {
            var s = CareerExRules.SelectSeason(Pool(23), 7u, 0, false);
            Assert.AreEqual(CareerExRules.MaxRounds, s.Count);
            Assert.AreEqual(s.Count, s.Select(t => t.key).Distinct().Count());
            var small = CareerExRules.SelectSeason(Pool(6), 7u, 0, false);
            CollectionAssert.AreEquivalent(Pool(6).Select(t => t.key), small.Select(t => t.key));   // a small pool rides every track
        }

        [Test] public void CareerExSelectSeasonWraps()
        {
            var pool = Pool(13);
            var order = pool.OrderBy(t => t.key, StringComparer.Ordinal).ToList(); CareerExRules.Shuffle(order, 5u);
            var season1 = CareerExRules.SelectSeason(pool, 5u, 1, false).Select(t => t.key).ToList();
            // items 10 .. 19 of the season order, wrapping over 13: 10, 11, 12, 0 .. 6
            var expected = Enumerable.Range(10, 10).Select(i => order[i % 13].key).ToList();
            CollectionAssert.AreEquivalent(expected, season1);
            Assert.AreEqual(10, season1.Distinct().Count());
        }

        [TestCase(11)] [TestCase(20)] [TestCase(23)] [TestCase(47)]
        public void CareerExEveryTrackComesUpWithinCeilNOverTenSeasons(int n)
        {
            var pool = Pool(n); int seasons = (n + 9) / 10;
            var seen = new HashSet<string>();
            for (int s = 0; s < seasons; s++) foreach (var t in CareerExRules.SelectSeason(pool, 0xC0FFEEu, s, false)) seen.Add(t.key);
            Assert.AreEqual(n, seen.Count);
        }

        [Test] public void CareerExCustomKeepsOrder()
        {
            var pool = Pool(14); pool.Reverse();
            var s = CareerExRules.SelectSeason(pool, 3u, 2, true);
            CollectionAssert.AreEqual(pool.Select(t => t.key), s.Select(t => t.key));   // no cap under MaxCustom, no shuffle
            Assert.AreEqual(CareerExRules.MaxCustom, CareerExRules.SelectSeason(Pool(40), 3u, 0, true).Count);
        }

        // ---- Settle

        [Test] public void CareerExSettleMatchesSameNameAndFillsLeftovers()
        {
            var c = Running(4);
            Record(c, 0, Ai("Alpha", 1), You(2), Ai("Bravo", 3));
            Assert.AreEqual(3, c.seats.Length);
            Assert.IsTrue(c.seats[0].you);
            Assert.AreEqual(2, c.rounds[0].place); Assert.AreEqual(11, c.rounds[0].points); Assert.AreEqual(CareerExRules.Settled, c.rounds[0].status);
            // round 2: Bravo again (same seat by name), Alpha gone: Charlie takes Alpha's free seat
            Record(c, 1, Ai("Charlie", 1), Ai("Bravo", 2), You(3));
            Assert.AreEqual(3, c.seats.Length);
            Assert.AreEqual(new[] { 3, 2, 0, 0 }, Seat(c, "Bravo").places);
            Assert.AreEqual(new[] { 1, 1, 0, 0 }, Seat(c, "Alpha").places);   // the seat keeps its first name
            Assert.AreEqual(24, Seat(c, "Alpha").points);
        }

        // a season of 10 rounds against 11 AI whose names never repeat (the field is drawn again every race), YOU 12th every round
        static CareerExChamp FreshFieldSeason(string id)
        {
            var c = new CareerExChamp { id = id };
            Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Combined, Pool(10), false));
            for (int r = 0; r < 10; r++)
                Record(c, r, Enumerable.Range(1, 11).Select(p => Ai(id + "/" + r + "/" + p, p)).Concat(new[] { You(12) }).ToArray());
            return c;
        }

        [Test] public void CareerExFreeSeatsAreShuffledDeterministically()
        {
            var a = FreshFieldSeason("nationals"); var b = FreshFieldSeason("nationals");
            for (int k = 0; k < a.seats.Length; k++) CollectionAssert.AreEqual(a.seats[k].places, b.seats[k].places);
            Assert.AreEqual(12, a.seats.Length);
            // every round every AI seat got exactly one of places 1..11
            for (int r = 0; r < 10; r++) CollectionAssert.AreEquivalent(Enumerable.Range(1, 11), a.seats.Where(s => !s.you).Select(s => s.places[r]));
            // not seat order: seat 1 does not win every round
            Assert.Less(a.seats[1].places.Count(p => p == 1), 10);
        }

        [Test] public void CareerExNoSeatIsFavouredWhenNamesChange()
        {
            const int champs = 300;
            var sum = new double[12];
            for (int k = 0; k < champs; k++)
            {
                var c = FreshFieldSeason("champ-" + k);
                for (int s = 1; s < 12; s++) sum[s] += c.seats[s].points / 10.0;
            }
            // the AI share places 1..11: 7 points a round on average; seat order used to hand seat 1 the win (12) every round
            for (int s = 1; s < 12; s++)
            {
                double avg = sum[s] / champs;
                Assert.That(avg, Is.InRange(6.0, 8.0), "seat " + s + " averages " + avg.ToString("0.00") + " points a round");
            }
        }

        [Test] public void CareerExSettleAddsASeatWhenTheFieldGrows()
        {
            var c = Running(3);
            Record(c, 0, You(1), Ai("A", 2));
            Record(c, 1, You(1), Ai("A", 2), Ai("B", 3), Ai("C", 4));
            Assert.AreEqual(4, c.seats.Length);
            Assert.AreEqual(new[] { 0, 3, 0 }, Seat(c, "B").places);
            Assert.AreEqual(10, Seat(c, "B").points);
        }

        [Test] public void CareerExSeatThatDidNotRideScoresZero()
        {
            var c = Running(3);
            Record(c, 0, You(2), Ai("A", 1), Ai("B", 3));
            Record(c, 1, You(1), Ai("A", 2));
            var b = Seat(c, "B");
            Assert.AreEqual(0, b.places[1]);
            Assert.AreEqual(10, b.points);   // only round 1's 3rd place
        }

        [Test] public void CareerExYouIsNeverMappedOntoAnAiSeat()
        {
            var c = Running(3);
            Record(c, 0, Ai("YOU", 1), Ai("Me", 2), You(3));
            Assert.AreEqual(1, c.seats.Count(s => s.you));
            Assert.AreEqual(3, c.seats[0].places[0]);
            Assert.AreEqual(2, c.seats.Count(s => !s.you));
            // a round without the player: YOU did not ride, no AI row takes seat 0
            Record(c, 1, Ai("YOU", 1), Ai("Me", 2));
            Assert.AreEqual(0, c.seats[0].places[1]);
            Assert.AreEqual(0, c.rounds[1].place); Assert.AreEqual(0, c.rounds[1].points);
            Assert.AreEqual(10, c.seats[0].points);
        }

        [Test] public void CareerExSettleOnlyTakesRecordedRounds()
        {
            var c = Running(3);
            Assert.IsFalse(CareerExRules.Settle(c, 0, CareerExRules.DefaultPointsOf));   // pending
            Record(c, 0, You(1));
            Assert.IsFalse(CareerExRules.Settle(c, 0, CareerExRules.DefaultPointsOf));   // already settled
            Assert.IsFalse(CareerExRules.Settle(c, 7, CareerExRules.DefaultPointsOf));
        }

        // ---- points, ties, medals

        [Test] public void CareerExPointsTwelveToOneThenZero()
        {
            for (int p = 1; p <= 12; p++) Assert.AreEqual(13 - p, CareerExRules.DefaultPointsOf(p));
            Assert.AreEqual(0, CareerExRules.DefaultPointsOf(13));
            Assert.AreEqual(0, CareerExRules.DefaultPointsOf(20));
            Assert.AreEqual(0, CareerExRules.DefaultPointsOf(0));
        }

        [Test] public void CareerExTiesGoToTheLastRoundThenTheOneBefore()
        {
            var c = Running(3);
            Record(c, 0, Ai("A", 1), Ai("B", 2), You(3));   // A 12, B 11, YOU 10
            Record(c, 1, Ai("B", 1), Ai("A", 2), You(4));   // A 23, B 23, YOU 19
            var st = CareerExRules.Standings(c);
            Assert.AreEqual("B", st[0].name);                // equal points: B was better in the last round
            Assert.AreEqual("A", st[1].name);

            var d = Running(3);
            Record(d, 0, Ai("A", 1), Ai("B", 3), You(2));   // A 12, YOU 11, B 10
            Record(d, 1, Ai("B", 1), You(4), Ai("A", 5));   // A 20, YOU 20, B 22
            Record(d, 2, You(1), Ai("A", 2), Ai("B", 3));   // YOU 32, A 31, B 32: B and YOU tie, last round YOU 1st
            st = CareerExRules.Standings(d);
            Assert.IsTrue(st[0].you);
            Assert.AreEqual("B", st[1].name);
        }

        [Test] public void CareerExTieAllTheWayPutsYouFirst()
        {
            var c = Running(3);
            c.rounds[0].raw = new[] { You(2), Ai("A", 2) }; c.rounds[0].status = CareerExRules.Recorded;   // (a shared place)
            Assert.IsTrue(CareerExRules.Settle(c, 0, CareerExRules.DefaultPointsOf));
            var st = CareerExRules.Standings(c);
            Assert.IsTrue(st[0].you);
            Assert.AreEqual(1, CareerExRules.YourPlace(c));
        }

        [Test] public void CareerExMedalOnlyWhenComplete()
        {
            var c = Running(3);
            Record(c, 0, You(1), Ai("A", 2));
            Record(c, 1, You(1), Ai("A", 2));
            Assert.AreEqual(-1, CareerExRules.Medal(c));
            Assert.IsFalse(CareerExRules.FinishSeason(c, m => 100, out _));
            Record(c, 2, Ai("A", 1), You(2));
            Assert.AreEqual(0, CareerExRules.Medal(c));
        }

        [Test] public void CareerExSkippedRoundsCountAsComplete()
        {
            var c = Running(3);
            Record(c, 0, Ai("A", 1), Ai("B", 2), You(3));
            c.rounds[1].status = CareerExRules.Skipped; c.rounds[2].status = CareerExRules.Skipped;
            Assert.AreEqual(-1, CareerExRules.NextRound(c));
            Assert.IsTrue(CareerExRules.SeasonComplete(c));
            Assert.AreEqual(2, CareerExRules.Medal(c));   // 3rd: bronze
            var none = Running(3);
            foreach (var r in none.rounds) r.status = CareerExRules.Skipped;
            Assert.AreEqual(-1, CareerExRules.Medal(none));   // nothing raced: no medal
        }

        [Test] public void CareerExNoMedalOutsideTheTopThree()
        {
            var c = Running(3);
            for (int r = 0; r < 3; r++) Record(c, r, Ai("A", 1), Ai("B", 2), Ai("C", 3), You(4));
            Assert.AreEqual(-1, CareerExRules.Medal(c));
            Assert.IsTrue(CareerExRules.FinishSeason(c, m => 100, out int medal));
            Assert.AreEqual(-1, medal); Assert.AreEqual(0, c.bonus); Assert.AreEqual(-1, c.lastMedal); Assert.AreEqual(1, c.seasonsDone);
        }

        // ---- season start / finish

        [Test] public void CareerExStartSeasonFreezesRoundsAndResetsSeats()
        {
            var c = new CareerExChamp { id = "nationals" };
            Assert.IsFalse(CareerExRules.StartSeason(c, CareerExIds.Combined, Pool(2), false));   // under MinRounds
            Assert.AreEqual(CareerExRules.Idle, c.state);
            Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Combined, Pool(12), false));
            Assert.AreEqual(CareerExRules.SeedOf(CareerExIds.Combined, "nationals"), c.seed);
            Assert.AreEqual(CareerExRules.Running, c.state); Assert.AreEqual(0, c.season);
            Assert.AreEqual(10, c.rounds.Length);
            Assert.AreEqual(1, c.seats.Length); Assert.IsTrue(c.seats[0].you); Assert.AreEqual(10, c.seats[0].places.Length);
            Assert.AreEqual(0, CareerExRules.NextRound(c));
            CollectionAssert.AreEqual(CareerExRules.SelectSeason(Pool(12), c.seed, 0, false).Select(t => t.key), c.rounds.Select(r => r.track));
        }

        [Test] public void CareerExFinishSeasonKeepsMedalsAndTheNextSeasonMovesOn()
        {
            var c = Running(3);
            uint seed = c.seed;
            for (int r = 0; r < 3; r++) Record(c, r, You(1), Ai("A", 2));
            Assert.AreEqual(-1, CareerExRules.NextRound(c));
            Assert.IsTrue(CareerExRules.FinishSeason(c, m => new[] { 5000, 3000, 2000 }[m], out int medal));
            Assert.AreEqual(0, medal);
            Assert.AreEqual(CareerExRules.Done, c.state);
            Assert.AreEqual(0, c.lastMedal); Assert.AreEqual(0, c.bestMedal); Assert.AreEqual(1, c.golds); Assert.AreEqual(1, c.seasonsDone);
            Assert.AreEqual(5000, c.bonus); Assert.IsFalse(c.bonusPaid);
            Assert.IsFalse(CareerExRules.FinishSeason(c, m => 1, out _));   // once
            c.bonusPaid = true;

            Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Combined, Pool(3), false));
            Assert.AreEqual(1, c.season); Assert.AreEqual(seed, c.seed);
            Assert.AreEqual(CareerExRules.Running, c.state); Assert.AreEqual(0, c.bonus); Assert.IsFalse(c.bonusPaid);
            Assert.AreEqual(1, c.seats.Length);
            for (int r = 0; r < 3; r++) Record(c, r, Ai("A", 1), Ai("B", 2), You(3));
            Assert.IsTrue(CareerExRules.FinishSeason(c, m => 7, out medal));
            Assert.AreEqual(2, medal); Assert.AreEqual(2, c.lastMedal); Assert.AreEqual(0, c.bestMedal);
            Assert.AreEqual(1, c.bronzes); Assert.AreEqual(2, c.seasonsDone); Assert.AreEqual(7, c.bonus);
        }

        [Test] public void CareerExResetChampAndIds()
        {
            var c = Running(3);
            for (int r = 0; r < 3; r++) Record(c, r, You(1));
            CareerExRules.FinishSeason(c, null, out _);
            CareerExRules.ResetChamp(c);
            Assert.AreEqual(CareerExRules.Idle, c.state); Assert.AreEqual(0, c.season); Assert.AreEqual(0, c.rounds.Length);
            Assert.AreEqual(-1, c.bestMedal); Assert.AreEqual(0, c.golds); Assert.AreEqual(0, c.seasonsDone);

            Assert.AreEqual("focused-untamed-supercross", CareerExIds.Focused(CareerExGame.Untamed, CareerExDiscipline.Supercross));
            Assert.IsTrue(CareerExIds.TryFocused("focused-alive-nationals", out var g, out var d));
            Assert.AreEqual(CareerExGame.Alive, g); Assert.AreEqual(CareerExDiscipline.Nationals, d);
            // every game an importer brings: saved by number and by name
            Assert.AreEqual(3, (int)CareerExGame.Unleashed);
            Assert.IsTrue(CareerExIds.TryFocused("focused-unleashed-supercross", out g, out d));
            Assert.AreEqual(CareerExGame.Unleashed, g); Assert.AreEqual(CareerExDiscipline.Supercross, d);
            Assert.AreEqual("MX VS ATV UNLEASHED", CareerExIds.Name(CareerExGame.Unleashed));
            Assert.AreEqual(4, (int)CareerExGame.MxUnleashed);
            Assert.IsTrue(CareerExIds.TryFocused("focused-mxunleashed-nationals", out g, out d));
            Assert.AreEqual(CareerExGame.MxUnleashed, g); Assert.AreEqual(CareerExDiscipline.Nationals, d);
            Assert.AreEqual("MX UNLEASHED", CareerExIds.Name(CareerExGame.MxUnleashed));
            CollectionAssert.AreEqual(new[] { CareerExGame.Alive, CareerExGame.Untamed, CareerExGame.Unleashed, CareerExGame.MxUnleashed }, CareerExIds.ImportedGames);
            Assert.AreEqual("ALIVE, UNTAMED, UNLEASHED OR MX UNLEASHED", CareerExIds.List(CareerExIds.ImportedGames, "OR"));
            Assert.AreEqual(CareerExVariant.Combined, CareerExIds.VariantOf("combined"));
            Assert.IsNull(CareerExIds.VariantOf("focused-x-y"));
            var s = new CareerExSave { variant = "combined" };
            var a = CareerExRules.Champ(s, "supercross", "SUPERCROSS");
            Assert.AreSame(a, CareerExRules.Champ(s, "supercross", null));
            Assert.AreEqual(1, s.champs.Length);
        }

        // ---- a round's life: Record, Skip, SettleRecorded, Pay

        [Test] public void CareerExRecordOnlyAPendingRoundOfItsTrack()
        {
            var c = Running(3);
            var rows = new[] { Ai("A", 1), You(2) };
            Assert.IsFalse(CareerExRules.Record(c, 0, "ev:other", rows));   // another track (the season started again)
            Assert.IsFalse(CareerExRules.Record(c, 5, c.rounds[0].track, rows));
            Assert.IsTrue(CareerExRules.Record(c, 0, c.rounds[0].track, rows));
            Assert.AreEqual(CareerExRules.Recorded, c.rounds[0].status);
            Assert.AreEqual(2, c.rounds[0].raw.Length);
            Assert.AreNotSame(rows[0], c.rounds[0].raw[0]);   // copied
            Assert.IsFalse(CareerExRules.Record(c, 0, c.rounds[0].track, new[] { You(1) }));   // CONTINUE CHAMPIONSHIP is final
            Assert.AreEqual(2, c.rounds[0].raw.Single(r => r.you).position);
            Assert.AreEqual(1, CareerExRules.NextRound(c));   // a recorded round is not next any more
            var idle = new CareerExChamp { id = "x", rounds = c.rounds };
            Assert.IsFalse(CareerExRules.Record(idle, 1, c.rounds[1].track, rows));   // no running season
        }

        [Test] public void CareerExSettleRecordedSetsPrizes()
        {
            var c = Running(3);
            Assert.IsTrue(CareerExRules.Record(c, 0, c.rounds[0].track, new[] { Ai("A", 1), You(2) }));
            Assert.IsTrue(CareerExRules.Record(c, 1, c.rounds[1].track, new[] { Ai("A", 1), Ai("B", 2) }));   // no local row: no place
            var done = CareerExRules.SettleRecorded(c, CareerExRules.DefaultPointsOf, r => 1000 - r.place);
            CollectionAssert.AreEqual(new[] { 0, 1 }, done);
            Assert.AreEqual(CareerExRules.Settled, c.rounds[0].status);
            Assert.AreEqual(2, c.rounds[0].place); Assert.AreEqual(11, c.rounds[0].points); Assert.AreEqual(998, c.rounds[0].prize); Assert.IsFalse(c.rounds[0].paid);
            Assert.AreEqual(0, c.rounds[1].place); Assert.AreEqual(0, c.rounds[1].prize); Assert.IsTrue(c.rounds[1].paid);
            CollectionAssert.IsEmpty(CareerExRules.SettleRecorded(c, CareerExRules.DefaultPointsOf, r => 5));   // once
            Assert.AreEqual(998, CareerExRules.Owed(c));
        }

        [Test] public void CareerExSkipAndSeasonEnd()
        {
            var c = Running(3);
            Assert.IsFalse(CareerExRules.Skip(c, 7));
            Assert.IsTrue(CareerExRules.Skip(c, 1));
            Assert.AreEqual(CareerExRules.Skipped, c.rounds[1].status);
            Assert.IsFalse(CareerExRules.Skip(c, 1));
            Assert.IsFalse(CareerExRules.Record(c, 1, c.rounds[1].track, new[] { You(1) }));   // a skipped round stays skipped
            Assert.AreEqual(0, CareerExRules.NextRound(c));
            Record(c, 0, You(1), Ai("A", 2));
            Assert.AreEqual(2, CareerExRules.NextRound(c));
            Assert.IsFalse(CareerExRules.SeasonComplete(c));
            Record(c, 2, Ai("A", 1), You(2));
            Assert.IsTrue(CareerExRules.SeasonComplete(c));
            Assert.AreEqual(0, c.seats[0].places[1]);
            Assert.IsTrue(CareerExRules.FinishSeason(c, m => 500, out int medal));
            Assert.AreEqual(1, medal);   // 23 points each: A won the last round raced (the skipped round counts for nobody)
        }

        [Test] public void CareerExPayStopsAtARefusalAndRetries()
        {
            var c = Running(3);
            for (int r = 0; r < 3; r++) Assert.IsTrue(CareerExRules.Record(c, r, c.rounds[r].track, new[] { You(1), Ai("A", 2) }));
            CareerExRules.SettleRecorded(c, CareerExRules.DefaultPointsOf, r => 100 * (r.place + 1));
            Assert.IsTrue(CareerExRules.FinishSeason(c, m => 5000, out _));
            Assert.AreEqual(3 * 200 + 5000, CareerExRules.Owed(c));
            var paid = new List<int>(); int allow = 2;
            int total = CareerExRules.Pay(c, Saved, a => { if (allow-- <= 0) return false; paid.Add(a); return true; }, out bool refused);
            Assert.IsTrue(refused); Assert.AreEqual(400, total); CollectionAssert.AreEqual(new[] { 200, 200 }, paid);
            Assert.IsTrue(c.rounds[0].paid); Assert.IsTrue(c.rounds[1].paid); Assert.IsFalse(c.rounds[2].paid); Assert.IsFalse(c.bonusPaid);
            Assert.AreEqual(200 + 5000, CareerExRules.Owed(c));
            total = CareerExRules.Pay(c, Saved, a => { paid.Add(a); return true; }, out refused);   // the retry pays the rest, nothing twice
            Assert.IsFalse(refused); Assert.AreEqual(5200, total); CollectionAssert.AreEqual(new[] { 200, 200, 200, 5000 }, paid);
            Assert.IsTrue(c.bonusPaid); Assert.AreEqual(0, CareerExRules.Owed(c));
            Assert.AreEqual(0, CareerExRules.Pay(c, Saved, a => { Assert.Fail("paid twice"); return true; }, out refused));
        }
        static bool Saved() => true;

        [Test] public void CareerExPayIsWriteAhead()
        {
            var c = Running(3);
            for (int r = 0; r < 3; r++) Assert.IsTrue(CareerExRules.Record(c, r, c.rounds[r].track, new[] { You(1), Ai("A", 2) }));
            CareerExRules.SettleRecorded(c, CareerExRules.DefaultPointsOf, r => 100);
            Assert.IsTrue(CareerExRules.FinishSeason(c, m => 5000, out _));
            // the progress cannot be written: nothing is paid, nothing is marked
            int saves = 0;
            Assert.AreEqual(0, CareerExRules.Pay(c, () => { saves++; return false; }, a => { Assert.Fail("paid before the progress was saved"); return true; }, out bool refused));
            Assert.IsTrue(refused); Assert.AreEqual(1, saves);
            Assert.IsFalse(c.rounds.Any(r => r.paid)); Assert.AreEqual(300 + 5000, CareerExRules.Owed(c));
            // each amount is marked paid and saved before it is paid; a refused one is un-marked and saved again
            var log = new List<string>(); int allow = 1;
            int total = CareerExRules.Pay(c, () => { log.Add("save " + c.rounds.Count(r => r.paid) + (c.bonusPaid ? "+bonus" : "")); return true; },
                a => { log.Add("pay " + a); return allow-- > 0; }, out refused);
            Assert.IsTrue(refused); Assert.AreEqual(100, total);
            CollectionAssert.AreEqual(new[] { "save 1", "pay 100", "save 2", "pay 100", "save 1" }, log);
            Assert.IsTrue(c.rounds[0].paid); Assert.IsFalse(c.rounds[1].paid); Assert.IsFalse(c.rounds[2].paid);
            Assert.AreEqual(200 + 5000, CareerExRules.Owed(c));
            log.Clear();
            Assert.AreEqual(5200, CareerExRules.Pay(c, () => { log.Add("save " + c.rounds.Count(r => r.paid) + (c.bonusPaid ? "+bonus" : "")); return true; }, a => { log.Add("pay " + a); return true; }, out refused));
            Assert.IsFalse(refused);
            CollectionAssert.AreEqual(new[] { "save 2", "pay 100", "save 3", "pay 100", "save 3+bonus", "pay 5000" }, log);
        }

        [Test] public void CareerExNewSeasonResetAndRestartKeepWhatIsOwed()
        {
            var c = Running(3);
            for (int r = 0; r < 3; r++) Assert.IsTrue(CareerExRules.Record(c, r, c.rounds[r].track, new[] { You(1), Ai("A", 2) }));
            CareerExRules.SettleRecorded(c, CareerExRules.DefaultPointsOf, r => 100);
            Assert.IsTrue(CareerExRules.FinishSeason(c, m => 5000, out _));
            Assert.AreEqual(0, CareerExRules.Pay(c, Saved, a => false, out bool refused));   // the wallet refuses
            Assert.IsTrue(refused); Assert.AreEqual(5300, CareerExRules.Owed(c));
            // NEW SEASON: the old rounds and bonus are gone, what they owed is carried
            Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Combined, Pool(3), false));
            Assert.AreEqual(0, c.bonus); Assert.AreEqual(5300, c.carry); Assert.AreEqual(5300, CareerExRules.Owed(c));
            // EDIT TRACKS (a running season started again) with a settled, unpaid round: carried on top
            Assert.IsTrue(CareerExRules.Record(c, 0, c.rounds[0].track, new[] { You(2), Ai("A", 1) }));
            CareerExRules.SettleRecorded(c, CareerExRules.DefaultPointsOf, r => 40);
            Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Custom, Pool(4), true));
            Assert.AreEqual(5340, CareerExRules.Owed(c));
            // RESET keeps it too, and a payment drains it once
            CareerExRules.ResetChamp(c);
            Assert.AreEqual(5340, CareerExRules.Owed(c));
            var paid = new List<int>();
            Assert.AreEqual(5340, CareerExRules.Pay(c, Saved, a => { paid.Add(a); return true; }, out refused));
            Assert.IsFalse(refused); CollectionAssert.AreEqual(new[] { 5340 }, paid);
            Assert.AreEqual(0, c.carry); Assert.AreEqual(0, CareerExRules.Owed(c));
            // a carried amount whose payment is refused stays owed
            c.carry = 70;
            Assert.AreEqual(0, CareerExRules.Pay(c, Saved, a => false, out refused));
            Assert.IsTrue(refused); Assert.AreEqual(70, c.carry);
        }

        [Test] public void CareerExSaveCheckOnlyCallsBrokenFilesCorrupt()
        {
            Assert.AreEqual(CareerExRules.SaveCheck.Corrupt, CareerExRules.CheckSave(null));
            Assert.AreEqual(CareerExRules.SaveCheck.Corrupt, CareerExRules.CheckSave(new CareerExSave { version = 0 }));
            Assert.AreEqual(CareerExRules.SaveCheck.Ok, CareerExRules.CheckSave(new CareerExSave()));
            Assert.AreEqual(CareerExRules.SaveVersion, new CareerExSave().version);
            Assert.AreEqual(CareerExRules.SaveCheck.Newer, CareerExRules.CheckSave(new CareerExSave { version = CareerExRules.SaveVersion + 1 }));   // a newer build's: left alone
        }

        [Test] public void CareerExPayMarksAZeroBonusPaid()
        {
            var c = Running(3);
            for (int r = 0; r < 3; r++) Assert.IsTrue(CareerExRules.Record(c, r, c.rounds[r].track, new[] { Ai("A", 1), Ai("B", 2), Ai("C", 3), You(4) }));
            CareerExRules.SettleRecorded(c, CareerExRules.DefaultPointsOf, r => 0);
            Assert.IsTrue(CareerExRules.FinishSeason(c, m => 5000, out int medal));
            Assert.AreEqual(-1, medal); Assert.AreEqual(0, c.bonus);
            Assert.AreEqual(0, CareerExRules.Pay(c, Saved, a => { Assert.Fail("nothing is owed"); return true; }, out bool refused));
            Assert.IsFalse(refused); Assert.IsTrue(c.bonusPaid); Assert.IsTrue(c.rounds.All(r => r.paid));
        }
    
        [Test] public void CareerExShuffleBeforeASeasonChangesOnlyTheOrder()
        {
            foreach (int n in new[] { 4, 23 })
                for (uint rnd = 1; rnd < 60; rnd++)
                {
                    var pool = Pool(n);
                    var c = new CareerExChamp { id = "supercross" };
                    var before = CareerExRules.SelectSeason(pool, CareerExRules.SeedOf(CareerExIds.Combined, c.id), 0, false).Select(t => t.key).ToList();
                    Assert.IsTrue(CareerExRules.ShuffleRounds(c, CareerExIds.Combined, pool, rnd));
                    Assert.AreNotEqual(0u, c.orderSalt);
                    Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Combined, pool, false));
                    var after = c.rounds.Select(r => r.track).ToList();
                    CollectionAssert.AreEquivalent(before, after);   // (the same tracks: the rotation is untouched)
                    CollectionAssert.AreNotEqual(before, after);
                }
            Assert.IsFalse(CareerExRules.ShuffleRounds(new CareerExChamp { id = "x" }, CareerExIds.Combined, Pool(2), 5));
        }

        [Test] public void CareerExShuffleOfARunningSeasonMovesOnlyRoundsToRace()
        {
            for (uint rnd = 0; rnd < 60; rnd++)
            {
                var c = new CareerExChamp { id = "supercross" };
                Assert.IsTrue(CareerExRules.StartSeason(c, CareerExIds.Combined, Pool(6), false));
                Record(c, 0, You(1));
                Assert.IsTrue(CareerExRules.Skip(c, 1));
                var fixed0 = c.rounds[0]; var fixed1 = c.rounds[1];
                var open = c.rounds.Skip(2).Select(r => r.track).ToList();
                Assert.IsTrue(CareerExRules.ShuffleRounds(c, CareerExIds.Combined, Pool(6), rnd));
                Assert.AreSame(fixed0, c.rounds[0]); Assert.AreSame(fixed1, c.rounds[1]);
                var now = c.rounds.Skip(2).Select(r => r.track).ToList();
                CollectionAssert.AreEquivalent(open, now); CollectionAssert.AreNotEqual(open, now);
                Assert.AreEqual(6, c.seats[0].places.Length);
            }
            var done = new CareerExChamp { id = "supercross" };
            Assert.IsTrue(CareerExRules.StartSeason(done, CareerExIds.Combined, Pool(3), false));
            for (int i = 0; i < 2; i++) Assert.IsTrue(CareerExRules.Skip(done, i));
            Assert.IsFalse(CareerExRules.ShuffleRounds(done, CareerExIds.Combined, Pool(3), 7));   // (one round left: nothing to move)
            Assert.IsTrue(CareerExRules.Skip(done, 2));
            Assert.IsTrue(CareerExRules.FinishSeason(done, m => 0, out _));
            Assert.IsFalse(CareerExRules.ShuffleRounds(done, CareerExIds.Combined, Pool(3), 7));   // (a finished season)
        }
    }
}
