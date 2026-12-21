// EXPANDED CAREER (COMBINED / FOCUSED / CUSTOM; not the original career, which keeps its own save and rules): the pure model and rules.
// A championship is a season of rounds over a pool of tracks (Reflex, imported Alive and Untamed tracks, OpenFrontEnd/CareerExTracks.cs),
// points per round against the AI field, gold / silver / bronze at the season's end. Credits are paid by the front end
// (OpenFrontEnd/CareerExStore.cs keeps the progress). No Unity here: the rules are tested in Tests/EditMode/CareerExRulesTests.cs.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Reflex.Port.RxCore
{
    /// The games whose tracks race: Reflex itself and every game the GAME LIBRARY imports. A new importer's game is one more value here (saved
    /// by number and by its lower-case name: never renumber or rename), its names in CareerExIds.Title / Name and its events in
    /// CareerExTracks.Classify; the pages, FOCUSED's games and CUSTOM's filters list the values of this enum.
    public enum CareerExGame { Reflex = 0, Alive = 1, Untamed = 2, Unleashed = 3, MxUnleashed = 4 }
    public enum CareerExDiscipline { Supercross = 0, Nationals = 1, Waypoint = 2, Supermoto = 3, Opencross = 4, EnduroCross = 5, Minimoto = 6 }
    public enum CareerExVariant { Combined, Focused, Custom }

    /// One raceable track of a pool. key: the stable round key ("ev:<OpenEvent.key>" for Reflex and Alive, "ut:<activity>:<mod id>" for
    /// Untamed); eventKey: OpenEvent.key when it was classified; activity: "National" | "Supercross" | "WaypointRace".
    public sealed class CareerExTrack
    {
        public string key, eventKey, name, activity;
        public CareerExGame game;
        public CareerExDiscipline discipline;
    }

    public static class CareerExIds
    {
        public const string Combined = "combined", Custom = "custom", CustomChamp = "custom";
        const string FocusedPrefix = "focused-";
        public static string Slug(CareerExGame g) => g.ToString().ToLowerInvariant();
        public static string Slug(CareerExDiscipline d) => d.ToString().ToLowerInvariant();
        /// "focused-untamed-supercross".
        public static string Focused(CareerExGame g, CareerExDiscipline d) => FocusedPrefix + Slug(g) + "-" + Slug(d);
        /// A COMBINED / FOCUSED championship's id: "supercross", "nationals", ...
        public static string Champ(CareerExDiscipline d) => Slug(d);

        public static bool TryGame(string slug, out CareerExGame g)
        {
            foreach (CareerExGame x in Enum.GetValues(typeof(CareerExGame))) if (Slug(x) == slug) { g = x; return true; }
            g = CareerExGame.Reflex; return false;
        }
        public static bool TryDiscipline(string slug, out CareerExDiscipline d)
        {
            foreach (CareerExDiscipline x in Enum.GetValues(typeof(CareerExDiscipline))) if (Slug(x) == slug) { d = x; return true; }
            d = CareerExDiscipline.Supercross; return false;
        }
        /// The game and discipline of a FOCUSED variant id (Focused).
        public static bool TryFocused(string variant, out CareerExGame g, out CareerExDiscipline d)
        {
            g = CareerExGame.Reflex; d = CareerExDiscipline.Supercross;
            if (variant == null || !variant.StartsWith(FocusedPrefix, StringComparison.Ordinal)) return false;
            var parts = variant.Substring(FocusedPrefix.Length).Split('-');
            return parts.Length == 2 && TryGame(parts[0], out g) && TryDiscipline(parts[1], out d);
        }
        /// The kind of a variant id: Combined, Custom or Focused; null for an unknown id.
        public static CareerExVariant? VariantOf(string variant) =>
            variant == Combined ? CareerExVariant.Combined : variant == Custom ? CareerExVariant.Custom : TryFocused(variant, out _, out _) ? CareerExVariant.Focused : (CareerExVariant?)null;

        /// Every game, in the pages' order.
        public static readonly CareerExGame[] Games = (CareerExGame[])Enum.GetValues(typeof(CareerExGame));
        /// The games that come from an importer (all but Reflex).
        public static readonly CareerExGame[] ImportedGames = Array.FindAll(Games, g => g != CareerExGame.Reflex);
        /// "UNTAMED"; "MX UNLEASHED" for the PS2 game, whose name is not "MX VS ATV ...".
        public static string Title(CareerExGame g) => g == CareerExGame.MxUnleashed ? "MX UNLEASHED" : g.ToString().ToUpperInvariant();
        /// "MX VS ATV UNTAMED", "MX UNLEASHED".
        public static string Name(CareerExGame g) => g == CareerExGame.MxUnleashed ? Title(g) : "MX VS ATV " + Title(g);
        /// "ALIVE, UNTAMED, UNLEASHED OR MX UNLEASHED" (last: "OR" / "AND").
        public static string List(IReadOnlyList<CareerExGame> games, string last)
        {
            var s = new System.Text.StringBuilder();
            for (int i = 0; i < games.Count; i++) s.Append(i == 0 ? "" : i == games.Count - 1 ? " " + last + " " : ", ").Append(Title(games[i]));
            return s.ToString();
        }
        public static string Title(CareerExDiscipline d) => d == CareerExDiscipline.EnduroCross ? "ENDUROCROSS" : d.ToString().ToUpperInvariant();
    }

    // ---- the save (JsonUtility in Assembly-CSharp: public fields only)

    [Serializable]
    public sealed class CareerExSave
    {
        public int version = 1;
        public string variant;
        /// "career" or "unlocked" (Unlock Everything keeps progress of its own); set by CareerExStore.Load.
        public string mode;
        /// CUSTOM: the picked track keys in play order.
        public string[] customTracks = new string[0];
        public CareerExChamp[] champs = new CareerExChamp[0];
    }

    [Serializable]
    public sealed class CareerExChamp
    {
        public string id, title;
        /// The current (or last) season, 0-based: "SEASON 1" is season 0.
        public int season;
        public uint seed;
        /// SHUFFLE (FOCUSED / COMBINED): mixed into the round order of the seasons started after it (SelectSeason's salt); 0 = never shuffled.
        public uint orderSalt;
        /// 0 idle (no season yet), 1 running, 2 done (the season finished: FinishSeason).
        public int state;
        public CareerExRound[] rounds = new CareerExRound[0];
        public CareerExSeat[] seats = new CareerExSeat[0];
        /// Medals 0 gold, 1 silver, 2 bronze, -1 none.
        public int lastMedal = -1, bestMedal = -1, golds, silvers, bronzes, seasonsDone;
        /// The season's medal bonus (credits; 0 without a medal) and whether it was paid.
        public bool bonusPaid;
        public int bonus;
        /// Credits still owed from a season that was replaced (NEW SEASON, EDIT TRACKS) or reset before they could be paid (CarryOwed).
        public int carry;
    }

    [Serializable]
    public sealed class CareerExRound
    {
        public string track, eventKey, name;
        public int game, discipline;
        /// 0 pending, 1 raw result recorded (unsettled), 2 settled, 3 skipped (track missing).
        public int status;
        public CareerExRow[] raw = new CareerExRow[0];
        /// The player's place (0: did not ride), points and prize of the round; paid once the prize is in the wallet.
        public int place, points, prize;
        public bool paid;
    }

    [Serializable]
    public sealed class CareerExRow { public string name; public bool you; public int position; }

    [Serializable]
    public sealed class CareerExSeat
    {
        public string name;
        public bool you;
        public int points;
        /// Per round, 0 = did not ride.
        public int[] places = new int[0];
    }

    public static class CareerExRules
    {
        public const int MinRounds = 3, MaxRounds = 10, MaxCustom = 30;
        public const int Pending = 0, Recorded = 1, Settled = 2, Skipped = 3;
        public const int Idle = 0, Running = 1, Done = 2;
        public const string YouName = "YOU";
        /// SeriesPoints 1 (places 1-12), the fallback when the game's table is not read.
        public static readonly int[] DefaultPoints = { 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1 };
        /// Prize per place 1-12 and medal bonus (gold, silver, bronze) when the game's table is not read.
        public static readonly int[] DefaultPrize = { 2000, 1500, 1250, 1000, 750, 500, 450, 400, 350, 300, 250, 200 };
        public static readonly int[] DefaultBonus = { 5000, 3000, 2000 };
        public static int DefaultPointsOf(int place) => place >= 1 && place <= DefaultPoints.Length ? DefaultPoints[place - 1] : 0;

        /// The progress file version this build writes (CareerExSave.version).
        public const int SaveVersion = 1;
        public enum SaveCheck { Ok, Corrupt, Newer }
        /// A parsed progress file: Corrupt (nothing parsed, or a version under 1: set aside, a new save starts), Newer (a later build's
        /// file: left alone, not read, nothing saved over it), else Ok.
        public static SaveCheck CheckSave(CareerExSave s) => s == null || s.version < 1 ? SaveCheck.Corrupt : s.version > SaveVersion ? SaveCheck.Newer : SaveCheck.Ok;

        /// FNV-1a 32 of the UTF-16 code units (TrackMods.Fnv).
        public static uint Fnv(string s) { uint h = 2166136261; foreach (char c in s ?? "") { h ^= c; h *= 16777619; } return h; }

        /// Fisher-Yates driven by xorshift32 (seed 0 is replaced: xorshift stays at 0).
        public static void Shuffle<T>(List<T> list, uint seed)
        {
            uint x = seed == 0 ? 0x6D2B79F5u : seed;
            for (int i = list.Count - 1; i > 0; i--)
            {
                x ^= x << 13; x ^= x >> 17; x ^= x << 5;
                int j = (int)(x % (uint)(i + 1));
                var t = list[i]; list[i] = list[j]; list[j] = t;
            }
        }

        /// The seed of a championship: fixed at its first season.
        public static uint SeedOf(string variant, string champId) => Fnv(variant + "/" + champId);

        /// The tracks of season `season` (0-based), in round order. keepOrder (CUSTOM): the pool as it is, up to MaxCustom. Otherwise the
        /// pool sorted by key and shuffled with seed; a pool of at most MaxRounds rides every track, a bigger one takes items
        /// [season*10 .. season*10+9] of that order, wrapping, so every track comes up within ceil(n/10) seasons; the picks are shuffled
        /// again with seed ^ (season+1)*0x9E3779B9 ^ salt for the round order (salt: the championship's orderSalt, set by SHUFFLE; it
        /// changes the order only, never which tracks a season takes).
        public static List<CareerExTrack> SelectSeason(IReadOnlyList<CareerExTrack> pool, uint seed, int season, bool keepOrder, uint salt = 0)
        {
            var src = (pool ?? Array.Empty<CareerExTrack>()).Where(t => t != null).ToList();
            if (keepOrder) return src.Take(MaxCustom).ToList();
            var order = src.OrderBy(t => t.key, StringComparer.Ordinal).ToList();
            Shuffle(order, seed);
            int n = order.Count;
            List<CareerExTrack> picked;
            if (n <= MaxRounds) picked = order;
            else
            {
                long start = (long)Math.Max(0, season) * MaxRounds;
                picked = new List<CareerExTrack>(MaxRounds);
                for (int i = 0; i < MaxRounds; i++) picked.Add(order[(int)((start + i) % n)]);
            }
            Shuffle(picked, seed ^ unchecked((uint)(Math.Max(0, season) + 1) * 0x9E3779B9u) ^ salt);
            return picked;
        }

        // ---- seasons

        /// The championship of a save (created idle when it has none yet).
        public static CareerExChamp Champ(CareerExSave s, string id, string title)
        {
            var c = s.champs?.FirstOrDefault(x => x != null && x.id == id);
            if (c != null) { if (!string.IsNullOrEmpty(title)) c.title = title; return c; }
            c = new CareerExChamp { id = id, title = title };
            s.champs = (s.champs ?? new CareerExChamp[0]).Where(x => x != null).Concat(new[] { c }).ToArray();
            return c;
        }

        /// Starts a season: the next one after a finished season (state 2), else the current one again (idle, or a running season that
        /// is restarted, e.g. CUSTOM's EDIT TRACKS). Freezes rounds[] from the pool (SelectSeason), resets the seats to YOU alone, clears
        /// the bonus (what the old season still owed is kept in carry: CarryOwed), state 1. The seed is fixed at the first season. False (nothing changed) for a pool under MinRounds.
        public static bool StartSeason(CareerExChamp c, string variant, IReadOnlyList<CareerExTrack> pool, bool keepOrder)
        {
            var tracks = (pool ?? Array.Empty<CareerExTrack>()).Where(t => t != null).ToList();
            if (c == null || tracks.Count < MinRounds) return false;
            if (c.seed == 0) c.seed = SeedOf(variant, c.id);
            if (c.state == Done) c.season++;
            if (c.season < 0) c.season = 0;
            var picked = SelectSeason(tracks, c.seed, c.season, keepOrder, keepOrder ? 0 : c.orderSalt);
            CarryOwed(c);
            c.rounds = picked.Select(t => new CareerExRound { track = t.key, eventKey = t.eventKey, name = t.name, game = (int)t.game, discipline = (int)t.discipline }).ToArray();
            c.seats = new[] { new CareerExSeat { name = YouName, you = true, places = new int[c.rounds.Length] } };
            c.bonus = 0; c.bonusPaid = false; c.state = Running;
            return true;
        }

        /// SHUFFLE of a FOCUSED / COMBINED championship (random: a fresh random number each press). A running season: its rounds still to race
        /// (status 0) swap places among themselves (raced, recorded and skipped rounds stay put; the seats' places move with them). No season
        /// yet (idle): a new orderSalt, so the season START makes rides the same tracks in another order. Never leaves the order as it was;
        /// false (nothing changed) with fewer than 2 rounds to move, a finished season, or a pool under MinRounds.
        public static bool ShuffleRounds(CareerExChamp c, string variant, IReadOnlyList<CareerExTrack> pool, uint random)
        {
            if (c == null) return false;
            if (c.state == Running)
            {
                var open = Enumerable.Range(0, c.rounds?.Length ?? 0).Where(i => c.rounds[i] != null && c.rounds[i].status == Pending).ToList();
                if (open.Count < 2) return false;
                var order = open.ToList();
                for (int t = 0; t < 8 && order.SequenceEqual(open); t++) Shuffle(order, random + (uint)t * 0x9E3779B9u);
                if (order.SequenceEqual(open)) { order.Add(order[0]); order.RemoveAt(0); }
                var rounds = c.rounds.ToArray();
                for (int k = 0; k < open.Count; k++) c.rounds[open[k]] = rounds[order[k]];
                foreach (var seat in c.seats ?? new CareerExSeat[0])
                {
                    if (seat?.places == null || seat.places.Length != rounds.Length) continue;
                    var places = seat.places.ToArray();
                    for (int k = 0; k < open.Count; k++) seat.places[open[k]] = places[order[k]];
                }
                return true;
            }
            if (c.state != Idle) return false;
            var tracks = (pool ?? Array.Empty<CareerExTrack>()).Where(t => t != null).ToList();
            if (tracks.Count < MinRounds) return false;
            if (c.seed == 0) c.seed = SeedOf(variant, c.id);
            var before = SelectSeason(tracks, c.seed, c.season, false, c.orderSalt).Select(t => t.key).ToList();
            if (before.Count < 2) return false;
            uint salt = random == 0 ? 1u : random;
            for (int t = 0; t < 16; t++, salt = unchecked(salt * 1664525u + 1013904223u))
            {
                if (salt == 0 || salt == c.orderSalt) continue;
                if (!SelectSeason(tracks, c.seed, c.season, false, salt).Select(x => x.key).SequenceEqual(before)) { c.orderSalt = salt; return true; }
            }
            return false;
        }

        /// The first round still to race (status 0), -1 when none.
        public static int NextRound(CareerExChamp c)
        {
            if (c?.rounds == null) return -1;
            for (int i = 0; i < c.rounds.Length; i++) if (c.rounds[i] != null && c.rounds[i].status == Pending) return i;
            return -1;
        }

        /// Every round settled or skipped (and at least one round).
        public static bool SeasonComplete(CareerExChamp c) => c?.rounds != null && c.rounds.Length > 0 && c.rounds.All(r => r != null && (r.status == Settled || r.status == Skipped));

        /// Ends a complete running season: the medal (Medal), lastMedal, bestMedal, the medal counters, seasonsDone, the bonus
        /// (bonusOfMedal(medal), 0 without a medal; bonusPaid false), state 2. False (nothing changed) when the season is not running
        /// or not complete.
        public static bool FinishSeason(CareerExChamp c, Func<int, int> bonusOfMedal, out int medal)
        {
            medal = -1;
            if (c == null || c.state != Running || !SeasonComplete(c)) return false;
            medal = Medal(c);
            c.lastMedal = medal;
            if (medal >= 0) c.bestMedal = c.bestMedal < 0 ? medal : Math.Min(c.bestMedal, medal);
            if (medal == 0) c.golds++; else if (medal == 1) c.silvers++; else if (medal == 2) c.bronzes++;
            c.seasonsDone++;
            c.bonus = medal >= 0 && bonusOfMedal != null ? Math.Max(0, bonusOfMedal(medal)) : 0;
            c.bonusPaid = false;
            c.state = Done;
            return true;
        }

        // ---- a round's life: raced (Record) or skipped (Skip), then settled and paid in the menus

        /// The race scene's result of a round (CONTINUE CHAMPIONSHIP): the rows kept raw, status 1. Only a pending round of that track (a
        /// round already recorded, settled or skipped, or a season started again meanwhile, keeps what it has): false.
        public static bool Record(CareerExChamp c, int roundIndex, string track, CareerExRow[] rows)
        {
            if (c?.rounds == null || c.state != Running || roundIndex < 0 || roundIndex >= c.rounds.Length) return false;
            var round = c.rounds[roundIndex];
            if (round == null || round.status != Pending || !string.Equals(round.track, track, StringComparison.Ordinal)) return false;
            round.raw = (rows ?? new CareerExRow[0]).Where(r => r != null).Select(r => new CareerExRow { name = r.name, you = r.you, position = r.position }).ToArray();
            round.status = Recorded;
            return true;
        }

        /// SKIP ROUND (the round's track is not installed): status 3, no place, no points, no prize. False unless the round is pending.
        public static bool Skip(CareerExChamp c, int roundIndex)
        {
            if (c?.rounds == null || c.state != Running || roundIndex < 0 || roundIndex >= c.rounds.Length) return false;
            var round = c.rounds[roundIndex];
            if (round == null || round.status != Pending) return false;
            round.raw = new CareerExRow[0]; round.place = round.points = round.prize = 0; round.paid = false;
            round.status = Skipped;
            return true;
        }

        /// Settles every recorded round (Settle) and sets its prize (prizeOf(round), the round's place set). The rounds settled, in order.
        public static List<int> SettleRecorded(CareerExChamp c, Func<int, int> points, Func<CareerExRound, int> prizeOf)
        {
            var done = new List<int>();
            if (c?.rounds == null) return done;
            for (int i = 0; i < c.rounds.Length; i++)
            {
                if (c.rounds[i] == null || c.rounds[i].status != Recorded || !Settle(c, i, points)) continue;
                var r = c.rounds[i];
                r.prize = r.place > 0 && prizeOf != null ? Math.Max(0, prizeOf(r)) : 0;
                r.paid = r.prize <= 0;
                done.Add(i);
            }
            return done;
        }

        /// What is still owed to the player: the carried amount (CarryOwed), the settled rounds' unpaid prizes, then the finished season's
        /// unpaid bonus.
        public static int Owed(CareerExChamp c)
        {
            if (c == null) return 0;
            int owed = Math.Max(0, c.carry) + (c.rounds ?? new CareerExRound[0]).Where(r => r != null && r.status == Settled && !r.paid && r.prize > 0).Sum(r => r.prize);
            if (c.state == Done && !c.bonusPaid && c.bonus > 0) owed += c.bonus;
            return owed;
        }

        /// Before the season's rounds and bonus are replaced (StartSeason) or wiped (ResetChamp): what they still owe is added to carry, so
        /// owed credits are never lost (Pay pays carry first).
        static void CarryOwed(CareerExChamp c)
        {
            long owed = Math.Max(0, c.carry) + (long)(c.rounds ?? new CareerExRound[0]).Where(r => r != null && r.status == Settled && !r.paid && r.prize > 0).Sum(r => (long)r.prize);
            if (c.state == Done && !c.bonusPaid && c.bonus > 0) owed += c.bonus;
            c.carry = (int)Math.Min(int.MaxValue, owed);
        }

        /// Pays what is owed (Owed: carry, the rounds, the bonus) write-ahead, one amount at a time: the amount is marked paid and persist() (the progress written) must
        /// succeed before pay(amount) is called, so a failed write or a crash in between can never pay it twice; a refused payment is
        /// un-marked and persisted again (it stays owed, to be retried). Stops at the first failure (refused: true). Amounts of 0 are marked
        /// paid without a payment. The credits paid.
        public static int Pay(CareerExChamp c, Func<bool> persist, Func<int, bool> pay, out bool refused)
        {
            refused = false; int total = 0;
            if (c == null || pay == null || persist == null) return 0;
            bool One(int amount, Action<bool> mark)
            {
                mark(true);
                if (!persist()) { mark(false); return false; }
                if (pay(amount)) return true;
                mark(false); persist();
                return false;
            }
            if (c.carry > 0)
            {
                int carried = c.carry;
                if (!One(carried, m => c.carry = m ? 0 : carried)) { refused = true; return total; }
                total += carried;
            }
            foreach (var r in c.rounds ?? new CareerExRound[0])
            {
                if (r == null || r.status != Settled || r.paid) continue;
                if (r.prize <= 0) { r.paid = true; continue; }
                if (!One(r.prize, m => r.paid = m)) { refused = true; return total; }
                total += r.prize;
            }
            if (c.state == Done && !c.bonusPaid)
            {
                if (c.bonus <= 0) c.bonusPaid = true;
                else if (!One(c.bonus, m => c.bonusPaid = m)) { refused = true; return total; }
                else total += c.bonus;
            }
            return total;
        }

        /// RESET: no season, no medals, back to season 1 (id, title and seed are kept; CUSTOM's track list lives in the save, not here; what
        /// is still owed is kept in carry).
        public static void ResetChamp(CareerExChamp c)
        {
            if (c == null) return;
            CarryOwed(c);
            c.season = 0; c.state = Idle; c.rounds = new CareerExRound[0]; c.seats = new CareerExSeat[0];
            c.lastMedal = c.bestMedal = -1; c.golds = c.silvers = c.bronzes = c.seasonsDone = 0;
            c.bonus = 0; c.bonusPaid = false;
        }

        // ---- standings

        static void EnsureSeats(CareerExChamp c)
        {
            int n = c.rounds?.Length ?? 0;
            var seats = (c.seats ?? new CareerExSeat[0]).Where(s => s != null).ToList();
            int you = seats.FindIndex(s => s.you);
            if (you < 0) seats.Insert(0, new CareerExSeat { name = YouName, you = true });
            else if (you > 0) { var y = seats[you]; seats.RemoveAt(you); seats.Insert(0, y); }
            foreach (var s in seats)
                if (s.places == null || s.places.Length != n) { var p = new int[n]; if (s.places != null) Array.Copy(s.places, p, Math.Min(n, s.places.Length)); s.places = p; }
            c.seats = seats.ToArray();
        }

        /// The seed of a round's free-seat order (Settle): the championship's seed, the season and the round.
        public static uint FreeSeatSeed(CareerExChamp c, int roundIndex) =>
            (c?.seed ?? 0) ^ unchecked((uint)(Math.Max(0, c?.season ?? 0) * 64 + roundIndex + 1) * 0x85EBCA6Bu);

        /// Settles a recorded round (status 1) onto the seats: seat 0 is YOU (the first local row); each other row, by position, takes a
        /// seat of the same name not used yet this round; the rows left, by position, take the unused seats in a shuffled order
        /// (FreeSeatSeed: deterministic, no seat favoured), else a new seat of their name. Each seat's place in the round is its row's position (0: did not ride); every seat's points are summed again with
        /// points(place). Sets the round's place and points and status 2. False (nothing changed) unless the round is recorded.
        public static bool Settle(CareerExChamp c, int roundIndex, Func<int, int> points)
        {
            if (c?.rounds == null || roundIndex < 0 || roundIndex >= c.rounds.Length) return false;
            var round = c.rounds[roundIndex];
            if (round == null || round.status != Recorded) return false;
            points = points ?? new Func<int, int>(DefaultPointsOf);
            EnsureSeats(c);
            var seats = c.seats.ToList();
            foreach (var s in seats) s.places[roundIndex] = 0;
            var rows = (round.raw ?? new CareerExRow[0]).Where(r => r != null && r.position > 0).OrderBy(r => r.position).ToList();
            var you = rows.FirstOrDefault(r => r.you);
            if (you != null) { seats[0].places[roundIndex] = you.position; rows.Remove(you); }
            var used = new bool[seats.Count]; used[0] = true;
            var left = new List<CareerExRow>();
            foreach (var r in rows)
            {
                int i = -1;
                for (int k = 1; k < seats.Count; k++) if (!used[k] && !seats[k].you && string.Equals(seats[k].name, r.name, StringComparison.Ordinal)) { i = k; break; }
                if (i < 0) { left.Add(r); continue; }
                used[i] = true; seats[i].places[roundIndex] = r.position;
            }
            // the unmatched rows take the free seats in an order shuffled per round (the AI field is drawn again every race: in seat order the
            // first seat would collect the best unmatched result of every round)
            var free = Enumerable.Range(1, seats.Count - 1).Where(k => !used[k] && !seats[k].you).ToList();
            Shuffle(free, FreeSeatSeed(c, roundIndex));
            int nextFree = 0;
            foreach (var r in left)
            {
                int i = nextFree < free.Count ? free[nextFree++] : -1;
                if (i < 0)
                {
                    seats.Add(new CareerExSeat { name = r.name ?? "", places = new int[c.rounds.Length] });
                    Array.Resize(ref used, seats.Count); i = seats.Count - 1;
                }
                used[i] = true; seats[i].places[roundIndex] = r.position;
            }
            foreach (var s in seats)
            {
                int sum = 0;
                for (int k = 0; k < s.places.Length; k++) if (s.places[k] > 0) sum += points(s.places[k]);
                s.points = sum;
            }
            c.seats = seats.ToArray();
            round.place = seats[0].places[roundIndex];
            round.points = round.place > 0 ? points(round.place) : 0;
            round.status = Settled;
            return true;
        }

        /// The seats best first: points; then the better place in the last round, then the round before, ... (did not ride is worst);
        /// then YOU first, then seat order.
        public static List<CareerExSeat> Standings(CareerExChamp c)
        {
            var seats = (c?.seats ?? new CareerExSeat[0]).Where(s => s != null).ToList();
            var order = Enumerable.Range(0, seats.Count).ToList();
            order.Sort((a, b) =>
            {
                var x = seats[a]; var y = seats[b];
                if (x.points != y.points) return y.points.CompareTo(x.points);
                int n = Math.Max(x.places?.Length ?? 0, y.places?.Length ?? 0);
                for (int r = n - 1; r >= 0; r--)
                {
                    int px = Place(x, r), py = Place(y, r);
                    if (px != py) return px.CompareTo(py);
                }
                if (x.you != y.you) return x.you ? -1 : 1;
                return a.CompareTo(b);
            });
            return order.Select(i => seats[i]).ToList();
        }
        static int Place(CareerExSeat s, int r) => s.places != null && r < s.places.Length && s.places[r] > 0 ? s.places[r] : int.MaxValue;

        /// The player's standings place (1-based), 0 when YOU has no seat.
        public static int YourPlace(CareerExChamp c) { var st = Standings(c); int i = st.FindIndex(s => s.you); return i + 1; }

        /// The season's medal: 0 gold, 1 silver, 2 bronze for the player's standings place 1 / 2 / 3, once every round is settled or
        /// skipped (and at least one was raced); -1 otherwise.
        public static int Medal(CareerExChamp c)
        {
            if (!SeasonComplete(c) || !c.rounds.Any(r => r.status == Settled)) return -1;
            int place = YourPlace(c);
            return place >= 1 && place <= 3 ? place - 1 : -1;
        }
    }
}
