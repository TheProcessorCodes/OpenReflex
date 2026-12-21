// MX vs ATV Untamed (Xbox 360): the import. Each chosen track of the player's own disc (UntamedImporter.Scan) is converted by the track
// builder (UxBuildTrack: the disc's level + the stock level SX_FortDodge, a national's NAT_Bedford, and more stock files of the player's
// Reflex library) into a custom track of the client: <Mods/Tracks>/Untamed/<short>/ = Beta_Sx_Track_Slot_1.dx9.{database,level,package,scene}
// (a freestyle arena: Beta_Fmx_Track_Slot_1, a free-ride track; a national: Beta_Nat_Track_Slot_1, a national), mod.ini, preview.png,
// sha256.txt and the import manifest untamed-import.json (TrackMods lists it; core/plan/UNTAMED_TRACKS.md, core/plan/UNTAMED_NATIONALS.md).
// A track is known by its short name (crawley and crawleyb are two tracks of one level, each with its own folder).
//   sources    only read: the disc (the scan's open volumes) and the Reflex library (an IUxLibrary; UxDirectoryLibrary reads an original
//              install or the client's game files, loose or packed, without Unity). Each track's five disc files are checked against
//              the supported disc again, the package included (the scan leaves that one out), and so are the other levels of the disc
//              it reads (a stadium's jumbotron still, the Sutherlin Valley calibration of a national's sky and light)
//   staging    <Mods/Tracks>/.untamed-<id>/ : 'w' the builder's work store (90 - 155 MB a stadium, up to 300 MB a national), 'o' the
//              track being built, 'previous'
//              a replaced track until the new one is in, 'lock' held open while the import runs. A dot name: TrackMods never lists it.
//              Removed when the import ends, however it ends; one a crashed import left is removed by the next import (a replaced track
//              still in it goes back first)
//   publish    one folder move on the same volume, after the result was checked (the rules TrackMods lists a track by, the files
//              re-hashed against sha256.txt): a track is there complete or not at all
//   replacing  Untamed/<short> is replaced only when it carries this importer's manifest, nothing in it changed since (every file it
//              lists re-hashed; no other file but the desktops' own, no folder) and the caller asks (options.replace). Any other
//              Untamed/<short> stops that stadium, before it is converted (UntamedImporter.DestinationProblem: the list's test too).
//              Untamed/<short>-v<n> (installed by hand) is never changed or removed: the result names it
//   removing   the importer removes only its own folders (staging, a replaced track) and never through a link: a link in one is
//              removed as a link, what it points at stays as it is
//   failures   a track that fails or is cancelled leaves nothing behind and the others go on; what holds for every chosen track (the
//              library, the folder, disk space, path lengths) is checked before anything is written and throws UntamedImportException
//   manifest   names the disc image / folder and the kind of library, never their paths (a track folder is shared as it is)
// Pure C# (System only): no Python, no native code.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// A precondition of the whole import failed (nothing was written): the message is for the player.
    public sealed class UntamedImportException : Exception
    {
        public UntamedImportException(string message) : base(message) { }
        public UntamedImportException(string message, Exception inner) : base(message, inner) { }
    }

    public enum UntamedImportState
    {
        /// Not reached (only inside a running import).
        Pending,
        /// Converted and installed.
        Imported,
        /// Not installed: error says why. Nothing of it was left behind.
        Failed,
        /// The import was cancelled before or while this stadium was converted. Nothing of it was left behind.
        Cancelled,
        /// The importer's track of this stadium is installed and a re-import was not asked for: left as it is.
        AlreadyImported,
    }

    public sealed class UntamedImportOptions
    {
        /// Replace the track this importer installed before (a re-import). False: such a stadium is reported AlreadyImported.
        public bool replace;
        /// Worker threads of the converter (0: one per processor). The track's files do not depend on it.
        public int threads;
        /// The free bytes of the volume a folder is on, null when unknown (default: System.IO.DriveInfo of the path's root; the client
        /// passes its own, which knows mount points and network shares). Unknown skips the disk space check.
        public Func<string, long?> freeBytes;
        /// The importer's own notes (a staging folder removed, a replaced track put back, a stadium's failure with its stack).
        public Action<string> log;
        /// The converter's log lines (thousands a stadium; null: dropped).
        public Action<string> converterLog;
        /// Tests: called when a stadium is built and checked, before it is published (the stadium, its work store, its staged folder).
        /// An exception fails that stadium.
        public Action<UntamedKnown, string, string> staged;
    }

    /// Where a running import is.
    public sealed class UntamedProgress
    {
        /// The stadium in progress (its disc level and menu name), its place among the chosen (0-based) and their number.
        public string level, name; public int index, count;
        /// What is being done ("Converting: terrain", "Installing").
        public string stage;
        /// 0..1 of this stadium, and of the whole import.
        public float track, overall;
    }

    public sealed class UntamedTrackResult
    {
        public UntamedKnown known;
        public string level, shortName, displayName;
        public UntamedImportState state;
        /// Why it failed (state Failed).
        public string error;
        /// Where it is, relative to Mods/Tracks ("Untamed/norton"; Imported and AlreadyImported).
        public string folder;
        /// It replaced the track imported before.
        public bool replaced;
        /// The four .dx9 files are those of the tested build (TestedBuild: byte for byte the files the converter's tests and the headless
        /// races ran on).
        public bool testedBuild;
        /// The copies installed by hand that are still there ("Untamed/norton-v3" ...): never changed; the player may delete them.
        public List<string> olderCopies = new List<string>();
        /// The installed files (name, size, sha256: the seven the manifest lists); their total size; the package's resources.
        public List<(string name, long bytes, string sha256)> files = new List<(string, long, string)>();
        public long bytes; public int assets;
        public double seconds;
        /// Seconds per step: 'disc check', the converter's steps (UxBuildResult.steps), 'track check', 'publish'.
        public List<KeyValuePair<string, double>> steps = new List<KeyValuePair<string, double>>();
        public List<string> warnings = new List<string>();
        public bool Ok => state == UntamedImportState.Imported;
        public override string ToString() => shortName + ": " + state + (error != null ? " (" + error + ")" : "") + (folder != null ? " -> " + folder : "");
    }

    public sealed class UntamedImportResult
    {
        /// One per chosen stadium, in the order given.
        public readonly List<UntamedTrackResult> tracks = new List<UntamedTrackResult>();
        /// Mods/Tracks (the full path) and the folder the tracks are in below it.
        public string tracksFolder, folder = UntamedImporter.TracksSubfolder;
        public bool cancelled;
        public double seconds;
        public int Imported => tracks.Count(t => t.Ok);
    }

    public static partial class UntamedImporter
    {
        /// The importer's version in the manifest (the converter's is UxBuildTrack.PORT).
        public const string ImporterVersion = "untamed-import/1";
        /// The staging folders in Mods/Tracks: ".untamed-" + 8 hex digits (a dot name: never taken for a track).
        public const string StagingPrefix = ".untamed-";
        /// The longest path the converter writes below its work store, with the suffix of a file being written (measured on the 30
        /// tracks: 62 characters, a stadium's; a national's at most 61, + ".tmp" and a counter); the test checks every staged path against it.
        public const int WorkPathBudget = 96;
        /// What a running import needs free besides the tracks themselves: one track's work store and its staged folder (measured: a
        /// stadium at most 211 MB, a national 403 MB: Pine Lakes' 293 MB work store and its 110 MB track, Copper Valley's 279 + 124 MB;
        /// a free ride map 497 MB, 2026-12-13).
        public const long StagingBytes = 550L << 20;
        const string SlotStem = "Beta_Sx_Track_Slot_1";
        /// The freestyle arenas' slot (free ride only: Open Reflex's KindOf maps the 'Fmx' token to FREE RIDE).
        const string FreeRideSlotStem = "Beta_Fmx_Track_Slot_1";
        /// The nationals' slot (Open Reflex's KindOf maps the 'Nat' token to a National track: FREE RIDE and RACE).
        const string NationalSlotStem = "Beta_Nat_Track_Slot_1";
        /// The slot file stem a track is installed under.
        public static string SlotStemOf(UntamedKnown k) => k.FreeRideOnly ? FreeRideSlotStem : k.National ? NationalSlotStem : SlotStem;

        // The four .dx9 files of the tested build (the track rows of tests/untamed_convert/check/expected.txt: what the converter writes from the
        // supported disc and a stock Reflex library, on any machine): short name -> database, package, scene; the level file is the same
        // for every stadium, another one (Base + FreeRide only) for every freestyle arena and a third (NAT_Bedford's) for every national.
        // The test compares this table with that file.
        const string TestedLevelSha256 = "62066933a86159f17112cb2cd8c68be56945974670f4709eec112c80f5d22b94";
        const string TestedFreeRideLevelSha256 = "5b3ef66e15ec0e8d7c3ffcfa98da4aff974fd5b478d773cf9264d861cec010ef";
        const string TestedNatLevelSha256 = "25c6163e1fe01a8ae1d20cba231c157e16ff4670fa9491d9184b9bedad89b3dd";
        /// The waypoint races' .level (a national slot with the WaypointRace activity).
        const string TestedWaypointLevelSha256 = "263dfb0c5763b639393bff73d5b790f284d73ed51cfb4a80b842ca44920d6ab5";
        static readonly Dictionary<string, string[]> TestedBuild = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "norton", new[] { "03eede68da897ac03a3d01b5a1ec1e184ddac9f85a631ef23de8820216a96bed", "1b578874f816d8c9f0ba0e02549835bfb5d03b96c83072214c84cebb5af81405", "599f929bd23d254a89b94abf82e8b3ecdf23c0db81334cabc3dbb204003d4d4c" } },
            { "capitalcity", new[] { "63c1d5213af22a17918e7eb48e93d49e034400a773fa5accd624b05847f90f08", "1b4b4b3d6e34d784094623dd6ab0567be2476f4dc827b0d09003edde088461d8", "98fe76e37a1933bcc05dd77134e40ab8f077a73ffb1ae3be8d6db66c734b448c" } },
            { "columbus", new[] { "d2363a691ae38bcbb74219b8c81085554690964900b1b25b0102f7200f2011f9", "2c7d94ca57166815e9194e36106262cd5ef6d0c00a7d04e7cbf4b0f0d5399fd6", "9fa25873977c87f759d956bf18f6782464811e54b7b54c66381ad706560e74d8" } },
            { "denton", new[] { "163938718d3835807b8dc9637036badac5b01683c0b8f72bdb0a23a16dc38c29", "c4568a6bbfa83192c9647fb95815bc6217eb6336bf75add5b3a1f6af811dcd7e", "5f9df68ce93a9a3a09a6b8b662ae76c438108b1196e8c642cd721c8784e32567" } },
            { "harrispark", new[] { "45314d6c0e2afebce3ba54cab2d72e605cebe29ddb50fedc60b6529bbff2e8c8", "f7a9853b634a5859cc7ad82c0fc2101701b147dd7d5f48a89861b0ffac87f159", "ca4b7528ffeaa4b1e4688720edbe6f696274a6e7caba547d261359a90542c020" } },
            { "foothills", new[] { "c18c37b52fd3b0451e229f6372344d45f06176c67a18cf77ec5a4377c1caf12d", "2dd4458d3c1a096bd6e1f6c10d07530435a11908eedb5b18ff1dc7945caa5398", "90725ea705c61355e3f89601ffcda39d42a4bc8f0d8f9dd144e57589048828bc" } },
            { "weststone", new[] { "9c8da4c0a0ea85c62b95b9f09da84f3345453f446f1d0349c07cf285d424c57a", "41ccdbb63521cf72fe5cc0c08a9ba91a0abe22b88fe8e59b0b1252877e5e66b3", "b0a84e58fd05600e4b5ce505a427bc0387e2bc258301980642c6b14fe4d7919e" } },
            { "jefferson", new[] { "c41de22ad871790d8632c2068536c6ee317f126de6a0337011ea295b51c6a65f", "d7425401e5e44a7f43b367e6b8a6905a9b1387282721aebca6a5112d5eedb5a6", "2de56a8fd890dff3852c9ef5466d16bf4c8dbc680d82c4667e9557e7d1f2456b" } },
            { "wilford", new[] { "05d07083f731b1b9aa4a387973b6f503058daf00b53449b4a29b24268954f17d", "7506ced40470a511994145bab9433b899701661d536900b05cb552ab493525db", "e53019a6924b050fb12056ffe1e4bdf4454ee6fe1a70cfa92e987ce8f69de642" } },
            { "bridgeport", new[] { "723e4022c361a15b9b8a2fedb9c1c3f3cca73e4d883824289ee44712db49401d", "62e52ad8dac0505510de31a6746a30d70df81071d857d0a9abcccd6df0ca75c0", "f4bd9c759550864ce262e7f7ebb9292725537c9218138bec4f92cfb65000af72" } },
            { "fairview", new[] { "5f616b99e8e1c945457ef69eedf9df077f1eac4aceff757b5d4ad3d857457da3", "83e7b08e7a75512573f8e9b03073de121b30a51cc9b08978e539d9186d4d53ba", "ab8dd8c900e41fc895fd1c6e74e6fbffee74bc51cbbd9eb29f95ac162c07606c" } },
            { "lincoln", new[] { "bca5f5b430012efe231f6dbf2ce64686c7b48034b5d0c5df15ba5b155bac00bf", "ff4c1a834f4dedfde8d3d6d64f7f08a43ad75a65f2d2ac75b20d22db1358add3", "6779df7a5776493f56cbaa574a9d36d516100bf08ddbdd5ada63dbe1bbbdf176" } },
            { "dyson", new[] { "fb42f478bdf040ff752aa2f48136cecd4efa480d00ea057a53f58efa98d231e2", "71d9fb0aeaaaa0741ad75f989737382d2c73487482aae9128da2ac92413cd397", "203d43083965af19ddbfedcfd71f68123d710b42e75562de2511178ef9310c90" } },
            { "edgewater", new[] { "70343260518ad816ed5a5a3a5cae85382056cd24cbcbce7241b79a1d9e1cc588", "a29298ebcb07eddc0415299c8e321866449d4379d5612b2adcfa846ea490d5e6", "767079933a6b3132aac71fb436e6c7895bb0635e20db7dc405914eb28a5d2036" } },
            { "rbwcenter", new[] { "deb76b2a9c65bb76cbb9cb79a9ef0efe0ec131d43ee28ab546faf0ac343afc9f", "3c083c8bf72e209f2894e2619fe34b103d7385ceed76cc4d4204ef39648b3ab8", "28e32aca9a6108ea7009492198e05b9ff06d9b80d7e9f52c2955def4471d0e3b" } },
            { "southbend", new[] { "c24e4df8fbe4471175e394a350f535795f97bf1fd49cf334a9f3df581fb570c6", "4de054d4778952f1fc2463fae393a0918a7b2154c356467cd457fc4fd717b97a", "42ec54e6300c5d7cb237157d78c3ea841e2606bc21e8e459e0331dc1eb59c6c5" } },
            { "thqspectrum", new[] { "190bf12adef2f095c1ca2a2a4651be6974ef45d5cc41277581ae4501a9d55f07", "8e3f19cc6c82acd19dcab67b237663ff19a6dfed0577c87fa402fd231f0ab1cf", "7480ada6c67475c52464c051d10e05e93c3e4497d7462b4266e513243ddb3e07" } },
            { "westlake", new[] { "b3a8b62f5da93dddd44b9dd39c65c652c57cc1bfaf26c348afc5c6f646f1d0fc", "a335bc78b409d642da8dc6e0858c4fd2a437a224c2758509cb03e670b4e83437", "47c0791ba5523684b9a182eb2f4b51c93ad0c90a3706801f07ba300fc6a19dd9" } },
            // the nationals (one .level for all, TestedNatLevelSha256)
            { "sutherlin", new[] { "e79f41ddee5d8da75d2a33e06a1c61aabd94a4f25459870ae3bd57d1b61360a7", "3bc732b7f002f8c7c49c56f6ee3fc840f31f6b94d6b703612387f5826ba2f658", "1627971d7edc73574d6c53ba6e402634c9a07c5ec21d6786459ffc34e100275b" } },
            { "clearwater", new[] { "6ea51a1e8f5671154bccd7c37075a0f3ea979fe6053dbfda9d05675278e402f8", "43cf0b8534e328144b7dba87e47e9eacbd4de77614a9933be9ff3aa34a990e9b", "462609c5ad549d79c65fa0f3de05b8b5129d09053dba0c8d1b258310ee808d0a" } },     // M13: --hf-under-parts erase
            { "coyoteridge", new[] { "ea60d2f00fc94474256e01f18f47ef9871a5a3dc051c76f418de7d5682b6cf2a", "67ecd1e94bcb7fca6db911870d4e2b4bd535395f3021d9d9778d9d795d0bbef6", "7018d9a1c8e40d9f4c30180d6905e2624ba42d46dc071f8441ec8796041de3a0" } },     // M13: --hf-under-parts erase
            { "crawley", new[] { "6d197db4443941d366df1ac1773d680e38fa69459339afd73ab7645144af457d", "f5af7c3b253eddc5783dae958ff0f14db7fe9aae1cb90951de824086293f7277", "bfcaf49ba9a1249dabd5d2efe7380f3029fa37441343bd8c663ca84ca291ddc1" } },     // M13: --hf-under-parts erase
            { "crawleyb", new[] { "ebb477affc2fb7c223ebb9defe6b5ad4ae13ae49bf0a2045be09f12b115203ae", "3f51f5f8dc6286a70a0603d4e5524d1147841622ff8873604c97793b46eeee0e", "c35eac099a520644e63a2b92a9e4776ac4c61ddd57c96059fe848f9c20ac76e1" } },     // M13: --hf-under-parts erase
            { "delsol", new[] { "71fe455943e97bf397d7db145accf4b57b3ec16192fe2f21d59822454acd955e", "adc3d95d1a5282cf77372ceb1dfbb233fcc46685bf763af9f1e15a547bb9affe", "c554abe67a9dc0435cbeaedcdc956a1b86f7d7eac2b2a2059849caedfb8d244d" } },     // M12: --hf-under-parts erase
            { "greenfield", new[] { "61c5f4ecd78f09b5278b01e6ca133bf9deefc7dd7f676f04e0991b006e82210e", "976af65f208555c3350c5208d4618c2d5b8a5f162507453e10f56366259ba66c", "4351913769ca4bcea3bfb5128a22cbbdbb52febaef3dd355116f9d49a95a1451" } },     // M13: --hf-under-parts erase
            { "kittery", new[] { "e6f1ce105c6c49a78d791e28fa8fd1b0c33def9b571e830e58d9fffd8434d344", "92b3419a95b65314ff9a3639ccb514b164d185e04c5e7155f21bcadc343112db", "4f88e7e30ab3a6b2fe07a3fb31ac1fb8c1fcfc2d978955119c2b50cebe19613f" } },     // M13: --hf-under-parts erase
            { "lakewood", new[] { "9efb141994786c5c8e57f2a6c2087254900a8a16a2fee9c4cb57a31f64deeb78", "8affa0fd1fff3aec9d38627919411e61ccdf97ac81476cc423d5c27a60bd99de", "d76deb9b1756fcfdccae22dd4a6bfff85c57dd00c06588087fd62878751bfed2" } },     // M13: --hf-under-parts erase
            { "pinelakes", new[] { "cc56b9d4a7c5ef88b8bf730e21446398bceeaf6aaae03b899489847d731a17be", "9b64217e0e866867e4cd93408df9bf1f7fd4570d96cbf461c04e64a590841bef", "00d486e6271a88cff0b716a42d53d22ba99c6ebbbb9fefc80122406f3c9fdfef" } },     // M13: --hf-under-parts erase
            { "splitoak", new[] { "fca59525d05dd65ff41b606ffa3771cfce340724d685a03b0e7dda3002a219fe", "c44ceba7d336f2aa7e3e3e63f12480a184a44d7f07a72725b33ddb3373f39233", "79f670e4b5cd36cbdf3039939390dcbc16b16f41b63c86990ee4257b222e9d9d" } },     // M13: --hf-under-parts erase
            { "splitoakb", new[] { "3f40e7c117e6a521b9ae7ae5a44191d2a889071f76572c26e3af4c43b751f045", "4784ecd869593315bb9601ccea6a5190d603c40b5ef4c7a3a0328dc1a9c834f2", "48180ac90a7ee2a0edee8a1d9fd90659b95073406e579534204e7c02499fdad4" } },     // M13: --hf-under-parts erase
            // the outdoor freestyle worlds (free ride: the freestyle arenas' .level, TestedFreeRideLevelSha256); since UxBuildTrack/6, Untamed's freestyle reset region closed into a perimeter (UNTAMED_FMX_OUTDOOR.md section 8)
            { "sutherlin-fmx", new[] { "8306575ba495d79500a39380ac312d2ce6a6043871d589fe91ab99fac7d97493", "fc083823df2682f3e149b60255c45e5007c2dd3609871322731601ae1de21fd6", "e0b8db9527a08e4a649015a9124fde90eab82e63c977a3997420e9543042a7e4" } },
            { "clearwater-fmx", new[] { "f4c0197582342e7853cc7c19015d0261f865774f40d0714bab97bb7b32552e17", "a81641aa6ffe6675b8f4aac1247f22f9cce9c3438446cc1b8f095170241458e4", "74a863e20b4c3fe5f3d264b09b8449d5fc2e4c65f9441ac4d5e15fac0e794b81" } },
            { "delsol-fmx", new[] { "f853953d656938770f1e7c534c3d183af0b3981366faca50ebf4568ea24c3728", "7099149db7775f2a65988fe08acad2f77522b9d5db70d39b514b4fcf7f8f9df3", "44f08131b46e49edebc985c34080806e787a151261801eb8b707ecfc240236bd" } },
            { "coyoteridge-fmx", new[] { "0193ef30ef04fd0d4456321211d51467b6bff6730a1baff3a1a0c227ccc2af73", "f4401f35b907511861c9751b87ade46ded0c458ce1d17be8b309dad726260a70", "f6422d69aefe8778b19bff9bdc3ab8582fc649f5d377cb9c94e94b889c994dee" } },
            { "compound", new[] { "fed6a4fbecee004c4f06cc11856560f2dad23e97bc4af978eccbd8170778e504", "7be31ae4245e0d457bb582c21e05014dbaa9f1ecf6cc5b73c228cff21e6b213a", "b8a4cc781573dea87738e9baa0d3a3100190afe333e23fec692a620b451f48ee" } },
            // the extra tracks (no expected.txt rows: the converter check's builds, tests/untamed_convert build --levels <short>, at 8e265930,
            // 2026-12-13). The supermoto and opencross courses and the authored laps take the nationals' .level (TestedNatLevelSha256)
            { "delsol-sm", new[] { "b218182281599c9c36d4c5f8522b75da000ab01a0b6dfd39653a4070a2ad3bb6", "d4ba73ab6f3be63ee9356a6405aea4f96fc91a40ada833197a91eb4732e6815b", "39f2fc160349e01f82501e9381a7b59d002e06fb10aed1976496701fd408640c" } },
            { "clearwater-sm", new[] { "ecaac474eb8f1aed1c5afeeff1aba0540de7e89189efad9b268019214f598e35", "9c3e8ef7774bf7407baaf81a591a11e49c88c67f394f0c2e54cf9c057ac4d4ed", "ff2f52665ba525ad0ce7e0189102c9e68fc0e256bfe188509512531af23c0927" } },
            { "crawley-sm", new[] { "32b86a5c25d221b7ff89159698d89f69e90da9578ec65bdc9ae857b564be7928", "8c6b4643e13ef71cdfbec2ea9683fadffa4dd8e0f614476a69dc805c66c8b23a", "6ddeb9265fc277d44c163f9fdb0f9561dae0d33686ae4b11d9caa50e5e55b5b7" } },
            { "greenfield-sm", new[] { "08284a4b6db478e45b3d9e7181ea9355566fb5a77f2170e47cc57514ab0bdd3b", "f5f5caabd652d51eb7fc9bc16899c47d9f2b5f9a3b99935c52b81657ff59c7d5", "56f79ec51b2bc2de1fe0a4fcc4526d11acf4d0b0ccc57faaa4893d3049f96d9e" } },
            { "pinelakes-sm", new[] { "46be89c4b7fce1bec5e1c103596b8932c75bb9521ffc16c0a28ecd6d429f0ea4", "37192d12ff046e317490ba5ed8bd9842589fc8facfe41461f2496d6df65dca8d", "8b4137f7fdb234ddb6918bc66e22d117e3b1b759824c004e2a85abf09c689882" } },
            { "splitoak-sm", new[] { "6eb476017d037b1c6af2d0df41faa431ae3aa2218497a6af9f30a47667c86770", "c9f67c9fc1f48e4c1ef26d932e90f4dbc839de2d1fa3561d90e1d8ababfaff27", "5e57f46d01207c231e619ba15d9b0c3d8c7ec457ed9155fe364f5d19e1516832" } },
            { "coyoteridge-opx", new[] { "01e49bc2f3b476c75cc40afa8838011447e226f1f2702cde20e415ad1374e282", "0ebc7d867e81ba03447e0edffee7a3e6ee334e13eda8d6e40b35153b82593cd6", "5a08868bb91aeb9a266218e8a867e3c584f187a6545a155d487a9f700570617b" } },
            { "sutherlin-opx", new[] { "c6ed649cc637f5d40f3df163891fbd6b0c2f34aea22589c189f2603b1e1ffaac", "49dce96ee6073e2977956e7cdf414818a1cc6bdb4bf1bf65b0872776420f05a3", "a5597d8c9f20774d08424a6a5300c5964333f2f0b5b230a59d07faa2e95bb8df" } },
            { "kittery-opx", new[] { "ebce47aa4cb2e2e046f4a907f04be89f342aa46036cc9958d970701d082ecd48", "4e46abbeadea0130d746c8d3d6e775a99178e3f84c56255ad1a5fd3777b769a6", "69b19bb0200fa6c9da4b85e1641f767a1f4037567bd42ccf3f997432514b3d1c" } },
            { "lakewood-opx", new[] { "6b58710595000bdc2a5fc3be6b9bccc697ba4cc2fb283902a33d9c5e6162ae21", "8e08b66b976bb7408b57399485bdb3f1d2b5d7671ef677b835508ad01a2cf678", "86c504320860da1f773397fa8c394986eb738cab9c8073e5759471477deade8b" } },
            { "lakewood-opx1", new[] { "065b9244f7f6edb528553806a0cd376a18e3a70688d379ad8cc8bf2858fe16fc", "c4c331d2c4bca7bbb0afccd95036c64d3b6cbe6a54f0d397a470e9a53b0f3000", "d9f2c7513cc0c0f60432a339a6a9478cd86d1cccb24a4e98f7807446af05e082" } },
            { "pinelakes-opx", new[] { "27de0b132f074d5ca96a4b1bbf52adf34c7562cd74c6fdaedf7a0bd1cb09d05d", "94768e642b9502cb6651c3d1f56b0e124122b779ad60d45e2ee318027037cf27", "f44d4146a9bf08d11778b661eec01eec92f368952deb46d98a60a8f40656c3c7" } },
            // the waypoint races: a .level of their own (TestedWaypointLevelSha256)
            { "kittery-wp", new[] { "398e9c90c110ccf29710dd30d73d95663d001a0463c60b64ceaed26edd9dab29", "3f50fd60ea051cc49f9b07b37fa1d96a174c1937cd368170267c5f84910a74f6", "6f9cf05551174d69d974bced61b0cf97112fd5d3e22584fed8d38d6b8981490d" } },
            { "delsol-wp", new[] { "5a90dc5c19fa5fe1474a45454e7ad4970161cc6044a3a7ce6908acfd9e2d1ee6", "25d266ddb125cda3aea11678b3f522d34587b25e7b3730063ae42dd2495e7e79", "729b25811ca4e6efc73d85c2dec2c0b284250eabc2ec424795fd2dfda6076d25" } },
            { "sutherlin-wp", new[] { "8066676343c2afedfdabfe8d1d53f623d6ee8e56846495a352938ce443a55f37", "797e3029579f40544eb0a8d48b6c61390020c7deaaf7b82eef42ef5d0491a39e", "6e81a9af81279f3274a2bae6b44579df5ee1065400382f2f3f9055842a0fbfd6" } },
            { "greenfield-wp", new[] { "74a4db444e42891e2a974c8ac99b78c639c536bc8a1b545aca2841044b54e719", "f690a936964f7288e41b485479a7b47b4a7391707bf4f42eda7daf34d830d143", "1a500628f43faebcfa5bfa4dba7d0928db4b7bf04eea6922b74a5b82c04817a2" } },
            { "splitoak-wp", new[] { "dd2e3d85400c953c1826d169e77aee7eda49f79589e55d7ab8fbbc9059d4bd32", "7beffd545bf9430a4d95e07e1c3981d068b53793954cefe525d85101f1f07d48", "855333cc52ad6f72e065732b3226c9c96ccfa074a1af7ac0081cdd7578b56bb9" } },
            { "pinelakes-road", new[] { "bebf6e6bce3b1d644a02ee1e923cacfe18cc283f6b59a365c3c080404ad1b943", "c51737e569a4d309aa92ab564b4ce19d58b2441fcbf462c29b1f65140727a759", "6d06386e0f9733f48c2be744db7b8e56897fcc5cb1d11f9770bac372c9d39986" } },
            { "pinelakes-road-down", new[] { "d45dfe951e420a718eb787ca22290fb7e644ac77b5ec70944879313b3c6025d7", "b5362061e9804d457c3e86709a8881ed775d46b5346cdf20d2073fddc10a719b", "61f315750bc219ca71a2178032f3b14c213b1cc7623637182ec53efd6e394f14" } },
            { "pinelakes-lake", new[] { "2fdb16d70cadc50ba216063de44de6163ce470f9a7a32680dfff51738303f40f", "35fae82738a6f4e7da16a01044e305b3c79cd3243ecfea1620be6e5d7f0e6acc", "40e831ca03987608ffaf551fc9a5cc0be8f76f253b6b42d017e69971bcc6eda7" } },
            { "pinelakes-lake-right", new[] { "460c6b01b9538a9386c4004a9c54b606e57440edea3b4980b5ee2efbe38e6a2e", "b19d03ea8d3ebf202e41dd61efaa59acd9782b5d1b47c48438cee08bd3ed0637", "ec4ef9c8596683fe12dd802db810a62edb294d93d176ac84b6a49ed946eded5f" } },
            { "splitoak-road-right", new[] { "db3ea41585c21b3a6eb63afb5b0d28ba0a87ffbf20b24a872597c631f53a1440", "4d21e2e48f570c04df835d36e4c3ad48069b20a2ce399e7f2968137847e585e7", "b141d33e98a0e60892bb44e231fc6379614f799956a808ce43f423dd7ad56da0" } },
            { "splitoak-road-left", new[] { "53988721b4360da48094551d9362a3242fbaf99d100e672b66a777ad328a1862", "06e94e5a151e5b8a82607c86d88260940c6eafcccc3cefb4af61341e79c84312", "ec1f59512f2a913fbb679b83d38947a2121bf50e31bcc1a9380c71792524ab2c" } },
            { "greenfield-trail-wp", new[] { "7e57c5d661cbd6ffc48cfc79fa8b1c77c6a5e6ce4613ee0f25f87f52ee7768c7", "9f16a7d9ba58ca7f2b31da0f17c0f2bb2ba2b226b941d1727699c0751d931bcc", "52fe2c07588ba08d9e47800126435a0a8606cb00cf68becdef49d1da58984796" } },
            // the authored laps (TestedNatLevelSha256)
            { "clearwater-oval", new[] { "fd2578e6f879cace72b3cacd16b3cc4ededb86b990f3e1772c07bc29ae7e0a7a", "a7f8db63c34dd0278ef061a74f909137839e184936221dcb818ba6a7311d173c", "da1bb777b5ac65442ee4109340ad849cf15378ef9b8eab79ba7f285ac447964f" } },
            { "crawley-oval", new[] { "c541b372a3e5f060eab1c585b517c04d1581f6ee43f2c2ae6bc1455626703250", "62d5ae6d539fca136a4ec4e74ce72ec240d8ab3181779d6b7f38a07bbe53ac13", "23a49c3bde4d084a6ed5334414979974b08288ccafbb9bcaffab7011958179a5" } },
            // (2026-12-14) the tuff block walls in place of the yellow stakes (UxAuthored.Markers.cs BlockWalls): tests/untamed_convert build --levels compound-race
            { "compound-race", new[] { "138738b6ceb6ab78b3fc3083325622c3f40d85e97c65fb65c86ce0cbb15adeee", "51d5ac7443ab7e607293a7d168e97f1ceca3c6a97767f405984b7b9db5d1460f", "df3736ac1bc6c71df2941366eb121d52aa8c7a34c200f3e6d76194ebe27b43eb" } },
            // the free ride maps (TestedFreeRideLevelSha256; Del Sol's built from delsol-fr-ruts); (2026-12-15, UxBuildTrack/12) one to one with Untamed's free ride: no entity outside its Base and FreeRide sub-scenes (UxFrDress.Skip): tests/untamed_convert build --levels <map>
            { "delsol-fr", new[] { "5a7ca8eb4523fb64334c10620909c03903883286071812492422015ac19d1f21", "4dd5ca9ff8c32dd85f08e7290510953e2bf430207c7b3a1d3b2be48e2499805f", "e77ba6c8732c71caf304a2b52c1e7a6f781b5c8982013f1b1e0c79483b270c87" } },
            { "sutherlin-fr", new[] { "f191ed956282a7fa4607c6d35c701debe1520b8467aa900a878fd17c3c303a45", "24f659e4238101f6677370b88c30bf80a7b1235d5c56ad467a0455ce205ccf1d", "d0b7fe0a3538319bf6150bf528b0f8ec7ebb3dc04ec4491b44916fdee096ea43" } },
            { "clearwater-fr", new[] { "d1381f636417e5b16cc9d840c59c1494955e79ea7f480afd3f902a35e5931fdf", "a41fe092e87160233944cebadf6e40819bb78c5bdd72cbdfbfd4e63ae13fb2c0", "a2d9d1935f88c95e329bfaea4186a9bc4e9efec3c4bb8fa49d284ae456676764" } },
            { "coyoteridge-fr", new[] { "925ddeb17729fe269812a893ebda9a4599a094417eda90334cb3402c7f16faed", "3a17f4f9076d52e1a9ef39ececcb8ea6f15609ae9186e00f3764607583594e53", "4c204323952ba564015aecec519e494d05cd65f6acb8c55e57b42fe0d978ba43" } },
            { "crawley-fr", new[] { "341b66944368144ce392a10933ac0081def1e07a3dfc77da16d040f6baa7c675", "c77a55440f126d1eb08295747b8329298c60d42563f82e913a894c3adb48313b", "c99383751b571298a1a872927c9e3460f2617bebac955b41b6f8e3edcbdbc7ed" } },
            { "greenfield-fr", new[] { "af8c4e42a07ff5c193750e8e4dc680e7f4f72839d3129daec425094ca53bc3db", "ccb105f4c474cabe9fafd9e648e1b3d59bfe5c7cbcc05476064eaa8dac3da397", "01ac66d674d0c2976c9d7380058a523e916d2b20f5bf1c4a7f9978f0967dfc44" } },
            { "kittery-fr", new[] { "aa799295c36a1780fd5a4aeefd33303d1ae25116b01a13541fb9be5c217fbdd1", "3941840e2b2f6513c46156ca11599e5aeb0fb3e3aaf909409a8c5ba5731fe802", "408ce157a7e679c543b89f85f62e5e60c5e56e19d92c82951a41fb917e839b5a" } },
            { "lakewood-fr", new[] { "c78faeaf55888af1110909d2a01cf15533232d65144e3ea783c64b4af55aca94", "cb48ebfd05f45dd1dc8b8006b993ba9e12c988c95cccf4a8d49340f9330646e6", "f71181c9c1046418970652bb5be341264b18a547d2cd3930cd1723f15e32030b" } },
            { "pinelakes-fr", new[] { "bdbf7aad18640e2568a3a947e06208f830d2f59d5b7f08258dd4656f11fecce1", "7640d57e1fa3a7066a6e51b610d49ac9cf1485f9fb9fff5ee76dde7b20fb5fd7", "d32d26030c65aaaeeb91ea33fd12a9087767971431574e27708bd031e60f4105" } },
            { "splitoak-fr", new[] { "d251df88d618a5681bda37b0de3a87c56714239d46d7b34d239b0194eec2be96", "522f7d34eacbf7a97fbaadb01b46073e57d82c6a8c2e50d6414ac0fec0c4a193", "13890a895217fac2c1df67a226de9b935f9b5b09ec5fbea16eae25b4e7d8520d" } },
        };

        /// The sha256 of a file of the tested build ("database", "level", "package", "scene"), null for a track outside the table.
        public static string TestedSha256(string shortName, string kind)
        {
            if (!TestedBuild.TryGetValue(shortName, out var row)) return null;
            switch (kind)
            {
                case "database": return row[0]; case "package": return row[1]; case "scene": return row[2];
                case "level":
                    var k = KnownTracks.FirstOrDefault(x => x.shortName == shortName);
                    return k != null && k.FreeRideOnly ? TestedFreeRideLevelSha256 : k != null && k.mode == "wp" ? TestedWaypointLevelSha256 : k != null && k.National ? TestedNatLevelSha256 : TestedLevelSha256;
            }
            return null;
        }

        /// A track imported before that this converter would write differently: its manifest names a converter version that writes this
        /// track other files than this one (SameTrackFiles) and one of its four .dx9 files is not the tested build's. False for a track of a
        /// version that writes the same files (whatever its files: a library that differs from the tested one is not an update), for no
        /// import and for a manifest that does not read.
        public static bool Outdated(string tracksFolder, UntamedKnown k)
        {
            string rel = ImportedFolder(tracksFolder, k);
            if (rel == null) return false;
            var m = ReadManifest(Path.Combine(tracksFolder, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (m == null || SameTrackFiles(m.Get("converter") as string, k)) return false;
            foreach (object fo in (List<object>)m.Get("files"))
            {
                if (!(fo is JObj f) || !(f.Get("name") is string name)) continue;
                int dot = name.LastIndexOf('.');
                string want = dot < 0 || name.IndexOf(".dx9.", StringComparison.OrdinalIgnoreCase) < 0 ? null : TestedSha256(k.shortName, name.Substring(dot + 1).ToLowerInvariant());
                if (want != null && !string.Equals(f.Get("sha256") as string, want, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// Whether a manifest's converter version (UxBuildTrack.PORT when it was imported) writes this track the same track files as this
        /// version: only this version. UxBuildTrack/8 is the merge of two converters that were both called /7 (the softness / ground overlay
        /// line and the visual review's, UxBuildTrack.PORT), as /5 and /6 each named two before: every kind's track files are this
        /// version's alone, so no older number is listed. A track of an older version whose four .dx9 files are the tested build's all
        /// the same is not outdated (Outdated). When a later version leaves a kind's track files alone, its older versions come back
        /// here for that kind (/9 left every track but Fairview alone, /10 every track but Lincoln, /11 every track but the Loading
        /// Compound Race, /12 every track but the ten free ride maps: NoEventDressing). /11 is a marker more than a converter change: compound-race's tuff block walls (PR #188) were first built under
        /// /10, so a /10 import of it may hold the yellow stakes; with /10 no longer the same for compound-race, Outdated compares its
        /// files with the tested build's and offers the old one again, while a /10 import of the rebuild (the tested build) is not.
        /// The free ride maps: UxBuildTrack/12 builds every one with only what Untamed's free ride holds (UxFrDress.FreeRideSubScenes: no
        /// event's dressing), so all ten differ from /11's.
        static bool NoEventDressing(UntamedKnown k) => k.mode == "fr";
        public static bool SameTrackFiles(string converter, UntamedKnown k) =>
            converter == UxBuildTrack.PORT
            || (converter == "UxBuildTrack/11" && !NoEventDressing(k))                                                                // /12 changed only the free ride maps' (NoEventDressing)
            || (converter == "UxBuildTrack/10" && !NoEventDressing(k) && k.shortName != "compound-race")                                // /11 changed only compound-race's (its tuff block walls)
            || (converter == "UxBuildTrack/9" && !NoEventDressing(k) && k.shortName != "lincoln" && k.shortName != "compound-race")     // /10 changed only Lincoln's (its reset zone)
            || (converter == "UxBuildTrack/8" && !NoEventDressing(k) && k.shortName != "fairview" && k.shortName != "lincoln" && k.shortName != "compound-race");   // /9 changed only Fairview's (its reset zones)

        // ------------------------------------------------------------------------------------------------ the Reflex library

        // What the converter reads of the player's Reflex library (the test records every read of an import of every track and asks
        // LibraryProblem about a library without each): the base, the levels its stock parts come from (UxStock's tables: material
        // templates, entity prototypes, the Tuff Blox wraps and bale parts, GL_Hay), and per track (OwnLevels) the water's two for the
        // EnduroCross arenas and the nationals with water, one more wrap's level for the freestyle arenas, and a national's glass, wraps and
        // stock tree species. Two of them come with downloadable content of Reflex (DLC): a track that needs one is the only one blocked
        // without it. (level, what it is to the import)
        const string StockParts = "a stock level the Untamed tracks take parts from";
        static readonly (string level, string what)[] StockLevels =
        {
            ("SX_FortDodge", "the stock supercross stadium every Untamed track is built on"),
            ("SX_FortDodgeB", StockParts), ("SX_Kingston", StockParts), ("SX_KingstonB", StockParts), ("SX_Manchester", StockParts),
            ("SX_ManchesterB", StockParts), ("SX_Springfield", StockParts), ("SX_SpringfieldB", StockParts), ("FR_Gibson", StockParts),
            ("Ctrl_AmbientAnimation", StockParts), ("FMX_BuenaVista", StockParts), ("FMX_BuenaVistaB", StockParts), ("FMX_Dover", StockParts),
            ("FMX_Springfield", StockParts), ("NAT_Bedford", StockParts), ("NAT_RenneB", StockParts),
        };
        const string Water = "the stock water", WaterSystem = "the stock water system; it comes with the game's downloadable Freight Yard supercross track";
        const string NatTrees = "a stock level whose trees an Untamed national's forest uses";
        /// The levels whose sponsor wraps a national's tuff blocks use besides the common ones (the reference's sponsor rule, by disc level for a
        /// national; a freestyle world, whose bales are its freestyle area's, by its short name).
        static readonly (string disc, string level)[] NatWrapLevels =
        {
            ("Sutherlin_Valley_WORLD", "TRX_Verde"), ("Split_Oak_WORLD", "NAT_Concord"), ("DelSol_World", "NAT_BedfordB"), ("DelSol_World", "NAT_Concord"),
            // the freestyle worlds (their freestyle area's bales; measured by the import test's probe library)
            ("sutherlin-fmx", "NAT_Concord"), ("delsol-fmx", "NAT_BedfordB"), ("delsol-fmx", "NAT_Concord"),
        };
        /// The stock levels one track needs besides the common ones (StockLevels), with what each is to it: from its mode, and for a national
        /// from its build options (UxTrackOptions.ForLevel: --ec-water nat, --material-map / --glass-map, --forest-species stock).
        static List<(string level, string what)> OwnLevels(UntamedKnown k)
        {
            var r = new List<(string level, string what)>();
            void Add(string level, string what) { if (!r.Any(x => x.level == level) && !StockLevels.Any(x => x.level == level)) r.Add((level, what)); }
            if (k.mode == "ec" || k.mode == "ui") { Add("FR_Alpine", Water); Add("SX_DLC01_FreightYard", WaterSystem); }   // (the compound has a water pit)
            else if (k.mode == "fmx" && !k.World) Add("NAT_Concord", "a stock national whose sponsor wrap a freestyle arena's tuff blocks use");
            else if (k.National || k.World)
            {   // a national, a freestyle world or free ride map on its national's world pipeline, or an extra race on its level: from the options
                var lv = UxCommon.Level(k.build);
                if (UxCommon.IsCompoundWorld(lv)) { Add("FR_Alpine", Water); Add("SX_DLC01_FreightYard", WaterSystem); }       // (the compound's race: its water pit)
                var o = UxTrackOptions.ForLevel(lv);
                if (o.ecWater == "nat") { Add("FR_Alpine", Water); Add("SX_DLC01_FreightYard", WaterSystem); }
                if (o.materialMap.Length > 0 || o.glassMap != null) Add("NAT_Stillwater", "a stock national whose glass the Untamed nationals' windows use");
                // (a free ride map: its world's and its freestyle area's wraps, measured by the import test's probe library)
                bool frMap = k.mode == "fr";
                foreach (var (key, level) in NatWrapLevels)
                    if (key == UxCommon.LevelKey(lv) || (k.National || frMap) && key == lv.disc || frMap && key == UxCommon.Level(lv.disc).shortName + "-fmx")
                        Add(level, "a stock level whose sponsor wraps an Untamed national's tuff blocks use");
                if (UxCommon.IsWaypointTrack(lv)) Add("FR_Alpine", "the stock level a waypoint race's gates are copied from");
                if (UxCommon.IsFrWorld(lv))          // a free ride map's own plants are made from a stock frond tree, material and shader (UxForest.Own)
                    foreach (var (n, t) in new[] { (UxForest.OWN_TEMPLATE_TREE, "tree"), (UxForest.OWN_TEMPLATE_MATERIAL, "material"), (UxForest.OWN_SHADER, "shader") })
                        if (UxStock.TreeRecord(n, t)?.source is string level) Add(level, "the stock level a free ride map's own plants are made from");
                if (o.forestSpecies == "stock")
                    foreach (string level in UxForest.StockSpeciesLevels(lv))
                        Add(level, level == "NAT_DLC05_Dalton" ? "the stock trees of the downloadable Dalton national; it comes with downloadable content of MX vs ATV Reflex" : NatTrees);
            }
            return r;
        }
        /// The tracks of a list, for a message ("Fairview Arena, Lincoln Memorial Arena and Sutherlin Valley").
        static string Names(List<UntamedKnown> list)
        {
            var n = list.Select(k => k.name).ToList();
            return n.Count <= 1 ? string.Join("", n) : string.Join(", ", n.Take(n.Count - 1)) + " and " + n[n.Count - 1];
        }
        /// The always-loaded game databases the converter prunes the stock base against, and the game's animation set table.
        static readonly string[] StockTables = { "AudioDependencies", "EngineDependencies", "Animations", "RiderPhysics", "AIData", "SnakeDatabase", "StuntDatabase" };
        const string AnimationSets = "AnimationSets.bxml";

        /// Why the Reflex library cannot give the converter what these tracks need, or null: a stock level or table that is not there
        /// (CheckLibrary: what every track needs first, then the first track's own problem). (That a stock file is the original's is checked
        /// when it is read: UxStock's md5 pins; Import reports the base's.)
        public static string LibraryProblem(IUxLibrary library, IEnumerable<UntamedKnown> tracks)
        {
            var c = CheckLibrary(library, tracks);
            return c.common ?? c.tracks.Select(kv => kv.Value).FirstOrDefault();
        }

        /// The same over a library folder (an original install, or the client's game files: ReflexInstall.Dir), opened only for the check.
        public static string LibraryProblem(string libraryFolder, IEnumerable<UntamedKnown> tracks)
        {
            var c = CheckLibrary(libraryFolder, tracks);
            return c.common ?? c.tracks.Select(kv => kv.Value).FirstOrDefault();
        }

        /// What the Reflex library lacks: for every track (common: the base, the common stock levels and tables; null when they are there),
        /// and per track (short name -> why, in the order given; only tracks with a problem): every level only some tracks need that the
        /// track lacks, each named with the tracks of the list that need it ("... which Sutherlin Valley, Clearwater and Pine Lakes need. The
        /// other tracks can be imported without it."; two levels: "have no A (...), which ... need, and no B (...), which ... need. The other
        /// tracks can be imported without them.").
        public sealed class LibraryCheck
        {
            public string common;
            public readonly UxOrdered<string, string> tracks = new UxOrdered<string, string>(StringComparer.Ordinal);
        }

        public static LibraryCheck CheckLibrary(IUxLibrary library, IEnumerable<UntamedKnown> tracks)
        {
            var c = new LibraryCheck();
            if (library == null) { c.common = "Your MX vs ATV Reflex game files were not found. Import (or connect) the Reflex game first: GAME LIBRARY."; return c; }
            var list = (tracks ?? new UntamedKnown[0]).Where(k => k != null).ToList();
            string lead = "Your MX vs ATV Reflex game files (" + library.Describe + ") ";
            string again = ", which the Untamed tracks need. Import the complete MX vs ATV Reflex game files (GAME LIBRARY) and try again.";
            try
            {
                foreach (var (level, what) in StockLevels)
                {
                    if (library.HasLevel(level)) continue;
                    if (level == UxStock.DEFAULT_STOCK_LEVEL)
                        c.common = lead + "have no " + level + " (Database/" + level + ".dx9.database): " + what + ". Import the complete MX vs ATV Reflex game files (GAME LIBRARY) and try again.";
                    else c.common = lead + "have no " + level + " (" + what + ")" + again;
                    return c;
                }
                foreach (string table in StockTables)
                    if (!library.HasLevel(table)) { c.common = lead + "have no " + table + ".dx9.database" + again; return c; }
                if (library.ReadRootFile(AnimationSets) == null) { c.common = lead + "have no " + AnimationSets + again; return c; }
                // each track's own levels: every one missing, each named with every listed track that needs it
                var own = list.Select(k => (k, levels: OwnLevels(k))).ToList();
                var has = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                bool Has(string level) { if (!has.TryGetValue(level, out bool h)) has[level] = h = library.HasLevel(level); return h; }
                foreach (var (k, levels) in own)
                {
                    if (c.tracks.Has(k.shortName)) continue;
                    var missing = new List<string>();
                    foreach (var (level, what) in levels)
                    {
                        if (Has(level)) continue;
                        var needing = own.Where(x => x.levels.Any(l => l.level == level)).Select(x => x.k).GroupBy(x => x.shortName).Select(g => g.First()).ToList();
                        missing.Add(level + " (" + what + "), which " + Names(needing) + (needing.Count == 1 ? " needs" : " need"));
                    }
                    if (missing.Count > 0)
                        c.tracks[k.shortName] = lead + "have no " + string.Join(", and no ", missing) + ". The other tracks can be imported without " + (missing.Count == 1 ? "it." : "them.");
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is UxException || e is AliveImportException)
            {
                c.common = lead + "can't be read: " + e.Message;
            }
            return c;
        }

        /// The same over a library folder, opened only for the check.
        public static LibraryCheck CheckLibrary(string libraryFolder, IEnumerable<UntamedKnown> tracks)
        {
            if (string.IsNullOrEmpty(libraryFolder)) return CheckLibrary((IUxLibrary)null, tracks);
            try { using (var library = new UxDirectoryLibrary(libraryFolder)) return CheckLibrary(library, tracks); }
            catch (Exception e) when (e is UxException || e is AliveImportException || e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
            {
                return new LibraryCheck { common = "Your MX vs ATV Reflex game files in " + libraryFolder + " can't be read: " + e.Message };
            }
        }

        // ------------------------------------------------------------------------------------------------ the import

        /// Converts and installs the chosen tracks one after another into tracksFolder/Untamed/<short>/ (see the file header).
        ///   found         the scan the tracks come from (its volumes stay open; the jumbotron picture of a stadium is made from
        ///                 another stadium of the same disc, a national's sky and light are calibrated on Sutherlin Valley of the same disc)
        ///   tracks        the chosen tracks (each Ok), in the order to import
        ///   tracksFolder  Mods/Tracks (TrackMods.Folder: read on the main thread); created when missing
        ///   library       the player's Reflex library (only read)
        ///   progress      called from this thread and the converter's
        /// Returns every chosen track's result. Throws UntamedImportException when nothing can be imported at all (nothing was written)
        /// and OperationCanceledException only when cancelled before the first track started; later a cancel ends in the result.
        public static UntamedImportResult Import(UntamedSources found, IEnumerable<UntamedTrackSource> tracks, string tracksFolder, IUxLibrary library,
                                                 UntamedImportOptions options, Action<UntamedProgress> progress, CancellationToken cancel)
        {
            options = options ?? new UntamedImportOptions();
            var log = options.log ?? (s => { });
            var chosen = (tracks ?? new UntamedTrackSource[0]).Where(t => t != null).ToList();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (string.IsNullOrEmpty(tracksFolder)) throw new UntamedImportException("The custom tracks folder (Mods/Tracks) was not found.");
            try { tracksFolder = Path.GetFullPath(tracksFolder); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { throw new UntamedImportException("The custom tracks folder can't be used: " + e.Message, e); }
            var result = new UntamedImportResult { tracksFolder = tracksFolder };
            foreach (var t in chosen)
                result.tracks.Add(new UntamedTrackResult { known = t.known, level = t.known.level, shortName = t.known.shortName, displayName = t.known.name, state = UntamedImportState.Pending });
            if (chosen.Count == 0) return result;
            foreach (var t in chosen)
                if (!t.Ok) throw new UntamedImportException(t.known.name + " can't be imported: " + t.problem);
            if (chosen.Select(t => t.known.shortName).Distinct(StringComparer.Ordinal).Count() != chosen.Count) throw new UntamedImportException("A track was chosen twice.");
            cancel.ThrowIfCancellationRequested();

            // ---- what holds for every track, before anything is written
            string problem = LibraryProblem(library, chosen.Select(t => t.known));
            if (problem != null) throw new UntamedImportException(problem);
            string stage;
            try
            {
                // (Mods/Tracks/Untamed is a file, or a link: no track could be published)
                string inTheWay = UntamedFolderProblem(ChildIgnoreCase(tracksFolder, TracksSubfolder) ?? Path.Combine(tracksFolder, TracksSubfolder));
                if (inTheWay != null) throw new UntamedImportException(inTheWay);
                Directory.CreateDirectory(tracksFolder);
                CleanStaging(tracksFolder, log);
                stage = Path.Combine(tracksFolder, StagingPrefix + Guid.NewGuid().ToString("N").Substring(0, 8));
                CheckPathLengths(tracksFolder, stage);
                CheckFreeSpace(tracksFolder, chosen, options);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                throw new UntamedImportException("The custom tracks folder " + tracksFolder + " can't be written: " + e.Message, e);
            }
            UxStock stock; UxBuildShared shared;
            try { stock = new UxStock(library); shared = new UxBuildShared(stock); }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) when (e is UxException || e is AliveImportException || e is IOException || e is UnauthorizedAccessException)
            {
                throw new UntamedImportException("Your MX vs ATV Reflex game files (" + library.Describe + ") can't be used for the Untamed tracks: " + e.Message, e);
            }

            FileStream lockFile = null;
            try
            {
                try
                {
                    Directory.CreateDirectory(stage);
                    lockFile = new FileStream(Path.Combine(stage, LockName), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    throw new UntamedImportException("The custom tracks folder " + tracksFolder + " can't be written: " + e.Message, e);
                }
                var verified = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // (disc file -> its sha256, each read once)
                for (int i = 0; i < chosen.Count; i++)
                {
                    var res = result.tracks[i];
                    if (cancel.IsCancellationRequested) { res.state = UntamedImportState.Cancelled; continue; }
                    var one = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        ImportTrack(found, chosen[i], res, i, chosen.Count, tracksFolder, stage, library, stock, shared, options, verified, progress, cancel);
                    }
                    catch (Exception e)
                    {
                        // a cancel surfaces as OperationCanceledException, alone or inside the converter's parallel loops
                        if (res.state == UntamedImportState.Imported) log("[untamed] " + res.shortName + " is installed; after that: " + e);   // (a progress callback that threw)
                        else if (cancel.IsCancellationRequested) { res.state = UntamedImportState.Cancelled; res.error = null; res.folder = null; }
                        else { res.state = UntamedImportState.Failed; res.error = Message(e); res.folder = null; log("[untamed] " + res.shortName + " failed: " + e); }
                    }
                    finally
                    {
                        // nothing of a track that did not get in stays: its work store and its staged folder
                        DeleteFolder(Path.Combine(stage, WorkName)); DeleteFolder(Path.Combine(stage, OutName));
                    }
                    res.seconds = one.Elapsed.TotalSeconds;
                }
                result.cancelled = result.tracks.Any(t => t.state == UntamedImportState.Cancelled);
            }
            finally
            {
                lockFile?.Dispose();
                RemoveStaging(tracksFolder, stage, log);
            }
            result.seconds = clock.Elapsed.TotalSeconds;
            return result;
        }

        /// The same over a Reflex library folder: an original install, or the client's game files (ReflexInstall.Dir).
        public static UntamedImportResult Import(UntamedSources found, IEnumerable<UntamedTrackSource> tracks, string tracksFolder, string libraryFolder,
                                                 UntamedImportOptions options, Action<UntamedProgress> progress, CancellationToken cancel)
        {
            if (string.IsNullOrEmpty(libraryFolder)) throw new UntamedImportException(LibraryProblem((IUxLibrary)null, null));
            UxDirectoryLibrary library;
            try { library = new UxDirectoryLibrary(libraryFolder); }
            catch (Exception e) when (e is UxException || e is AliveImportException || e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
            {
                throw new UntamedImportException("Your MX vs ATV Reflex game files in " + libraryFolder + " can't be read: " + e.Message, e);
            }
            using (library) return Import(found, tracks, tracksFolder, library, options, progress, cancel);
        }

        const string LockName = "lock", WorkName = "w", OutName = "o", PreviousName = "previous";

        /// An exception as one sentence for the player (the first cause of a parallel loop's).
        static string Message(Exception e)
        {
            if (e is AggregateException a) e = a.Flatten().InnerExceptions.FirstOrDefault() ?? e;
            string m = (e.Message ?? "").Trim();
            if (m.Length == 0) m = e.GetType().Name;
            if (e is UxException || e is AliveImportException || e is UntamedImportException || e is IOException || e is UnauthorizedAccessException) return m;
            return e.GetType().Name + ": " + m;
        }

        static string Rel(string shortName) => TracksSubfolder + "/" + shortName;

        static void ImportTrack(UntamedSources found, UntamedTrackSource src, UntamedTrackResult res, int index, int count, string tracksFolder, string stage,
                                IUxLibrary library, UxStock stock, UxBuildShared shared, UntamedImportOptions options, Dictionary<string, string> verified,
                                Action<UntamedProgress> progress, CancellationToken cancel)
        {
            var k = src.known;
            var lv = UxCommon.Level(k.build);                // (the converter's row, by short name: a national's B line shares its disc level with the A line)
            void Report(string what, float f)
            {
                f = Math.Min(1f, Math.Max(0f, f));
                progress?.Invoke(new UntamedProgress { level = k.level, name = k.name, index = index, count = count, stage = what, track = f, overall = (index + f) / count });
            }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            void Took(string step) { res.steps.Add(new KeyValuePair<string, double>(step, clock.Elapsed.TotalSeconds)); clock.Restart(); }
            Report("Checking the disc files", 0f);
            res.olderCopies = HandInstalled(tracksFolder, k);

            // ---- what is installed already
            Destination(tracksFolder, k, out string untamed, out string dest, out string rel);
            string shown = "Mods/Tracks/" + rel;
            string inTheWay = DestinationProblem(untamed, dest, rel, k);
            if (inTheWay != null) throw new UxException(inTheWay);
            bool replacing = false;
            if (Directory.Exists(dest))
            {
                if (!options.replace) { res.state = UntamedImportState.AlreadyImported; res.folder = rel; return; }
                RequireUnchanged(dest, shown, cancel);
                RequireFree(dest, shown);
                replacing = true;
            }

            // ---- the disc files, against the supported disc (the scan checked all but the package)
            var hashes = VerifySource(src, verified, cancel);
            Report("Checking the disc files", 0.02f);
            var o = UxTrackOptions.ForLevel(lv);
            o.threads = options.threads;
            // the other levels of the same disc the build reads, found and checked before it starts (else a missing one stops the build late)
            foreach (var (level, why) in OtherDiscLevels(k, lv, o))
            {
                if (string.Equals(level, k.level, StringComparison.OrdinalIgnoreCase)) continue;
                var other = found?.tracks.FirstOrDefault(t => string.Equals(t.known.level, level, StringComparison.OrdinalIgnoreCase) && t.Ok && ReferenceEquals(t.volume, src.volume) && t.directory == src.directory)
                            ?? found?.tracks.FirstOrDefault(t => string.Equals(t.known.level, level, StringComparison.OrdinalIgnoreCase) && ReferenceEquals(t.volume, src.volume) && t.directory == src.directory);
                if (other == null) throw new UxException(k.name + " needs " + level + " of the same disc (" + why + "), which was not found; choose the whole disc");
                if (!other.Ok) throw new UxException(k.name + " needs " + level + " of the same disc (" + why + "): " + other.problem);
                VerifySource(other, verified, cancel);
            }
            Took("disc check");
            Report("Reading the disc", 0.04f);

            // ---- build into the staging folder
            string work = Path.Combine(stage, WorkName), outDir = Path.Combine(stage, OutName);
            DeleteFolder(work); DeleteFolder(outDir);
            var disc = new UxDisc(src.volume, src.directory, src.root);          // (not disposed: the volume is the scan's)
            var ctx = new UxContext { lv = lv, disc = disc.Level(lv, cancel), library = library, stock = stock, work = new UxWork(work), cancel = cancel, log = options.converterLog ?? (s => { }) };
            UxBuildResult built = UxBuildTrack.Build(ctx, disc, o, outDir, (f, text) => Report(StageText(text), 0.04f + 0.90f * f), cancel, shared);
            ctx.disc.ClearCache();
            res.steps.AddRange(built.steps); clock.Restart();

            // ---- the result: what TrackMods lists a track by, and the files as they are on the disk
            Report("Checking the track", 0.95f);
            var problems = CheckTrack(outDir, built, k.FreeRideOnly, k.National, UxCommon.IsSupercrossCourse(lv), UxCommon.IsWaypointTrack(lv));
            if (problems.Count > 0) throw new UxException("the converted track does not pass its checks: " + string.Join("; ", problems));
            bool tested = true;
            foreach (string kind in UxCommon.SlotFileKinds)
            {
                string name = UxCommon.SlotFileName(built.slot, kind), want = TestedSha256(k.shortName, kind);
                string got = built.files.Where(f => f.name == name).Select(f => f.sha256).FirstOrDefault();
                if (want == null || got != want) tested = false;
            }
            if (!tested) res.warnings.Add("the track's files differ from the tested build (another version of a stock Reflex file, or of the converter)");
            res.warnings.AddRange(built.warnings);
            // the builder's list leaves out sha256.txt itself
            var files = built.files.ToList();
            string listFile = Path.Combine(outDir, UxPackage.SHA256);
            files.Add((UxPackage.SHA256, new FileInfo(listFile).Length, UxBin.Sha256File(listFile)));
            var manifest = Manifest(src, lv, built, files, hashes, library, tested, o);
            File.WriteAllText(Path.Combine(outDir, ManifestName), UxJson.Dumps(manifest, 1, false, false) + "\n", new UTF8Encoding(false));
            Took("track check");
            options.staged?.Invoke(k, work, outDir);
            cancel.ThrowIfCancellationRequested();
            clock.Restart();

            // ---- publish: the track imported before set aside, the new folder moved in (the old one back if that fails)
            Report("Installing", 0.97f);
            Publish(stage, outDir, untamed, dest, k.shortName, replacing, shown);
            res.state = UntamedImportState.Imported; res.folder = rel; res.replaced = replacing; res.testedBuild = tested;
            res.files = files; res.bytes = files.Sum(f => f.bytes); res.assets = built.assets;
            res.olderCopies = HandInstalled(tracksFolder, k);
            Took("publish");
            Report("Done", 1f);
        }

        /// The other levels of the same disc a track's build reads (level, why), for the import to find and verify before it builds: a
        /// stadium's jumbotron still is made from a texture of another stadium (UxScreens; the Minimoto and freestyle arenas show the supercross
        /// stadiums' Untamed logo; a national or freestyle world has no screen), and a world's options may read more (UxTrackOptions.RequiredDiscLevels:
        /// --level-env untamed calibrates its sky and light on Sutherlin Valley).
        static List<(string level, string why)> OtherDiscLevels(UntamedKnown k, UxLevelRow lv, UxTrackOptions o)
        {
            var r = new List<(string level, string why)>();
            if (!k.National && !k.World && k.HasRaceLine) r.Add((k.mode == "ec" ? "Fairview_STADIUM" : "WestStone_STADIUM", "its screen picture is made from it"));
            if (UxCommon.IsCompoundWorld(lv)) r.Add((UxCommon.COMPOUND_EC_LEVEL, "its rocks and logs are drawn with that arena's rock, bark and stump-top textures"));
            foreach (string level in o.RequiredDiscLevels(lv))
                r.Add((level, level == UxSkyEnv.CAL_LEVEL ? "its sky and light are calibrated on it" : "the build reads it"));
            return r;
        }

        /// The builder's step texts for the progress screen ("converting: terrain" -> "Converting: terrain").
        static string StageText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "Converting";
            if (text == "done") return "Checking the track";
            return char.ToUpperInvariant(text[0]) + text.Substring(1);
        }

        // ------------------------------------------------------------------------------------------------ the sources

        /// The track's five disc files against the supported disc: sizes, and the SHA-256 of the database, the scene, the race line
        /// and the package (read in pieces). Returns kind -> sha256 ("level" too: the table has no hash for it). Throws when one differs.
        static JObj VerifySource(UntamedTrackSource s, Dictionary<string, string> verified, CancellationToken cancel)
        {
            var k = s.known; var files = Files(s);
            string[] kinds = { "level", "database", "package", "scene", "tdf07" };
            string[] want = { null, k.databaseSha256, k.packageSha256, k.sceneSha256, k.tdfSha256 };
            var o = new JObj();
            for (int i = 0; i < 5; i++)
            {
                string name = i < 4 ? k.level + ".xenon." + Suffixes[i] : k.TdfName;
                if (i == 4 && !k.HasRaceLine) continue;                                     // the loading compound has no race line
                if (files[i] == null) throw new UxException(name + " is missing on the disc");
                if (files[i].size != k.sizes[i]) throw new UxException(name + " differs from the supported disc (size)");
                string key = s.volume.origin + "|" + files[i].path;
                if (!verified.TryGetValue(key, out string sha))
                {
                    sha = Sha256(s.volume, files[i], cancel);
                    if (want[i] != null && sha != want[i]) throw new UxException(name + " differs from the supported disc");
                    verified[key] = sha;
                }
                o.Set(kinds[i], sha);
            }
            // the other race lines the build reads (UntamedKnown.also)
            var also = new JObj();
            foreach (var (file, size, wantSha) in k.also)
            {
                var f = AlsoFile(s, file);
                if (f == null) throw new UxException(file + " is missing on the disc");
                if (f.size != size) throw new UxException(file + " differs from the supported disc (size)");
                string key = s.volume.origin + "|" + f.path;
                if (!verified.TryGetValue(key, out string sha))
                {
                    sha = Sha256(s.volume, f, cancel);
                    if (sha != wantSha) throw new UxException(file + " differs from the supported disc");
                    verified[key] = sha;
                }
                also.Set(file, sha);
            }
            if (k.also.Length > 0) o.Set("also", also);
            return o;
        }

        /// The SHA-256 of a volume's file, read in pieces of 4 MB.
        static string Sha256(Volume v, VolumeFile f, CancellationToken cancel)
        {
            const int Piece = 4 << 20;
            using (var h = SHA256.Create())
            {
                for (long at = 0; at < f.size; at += Piece)
                {
                    cancel.ThrowIfCancellationRequested();
                    int n = (int)Math.Min(Piece, f.size - at);
                    byte[] b = v.ReadRange(f, at, n, cancel);
                    if (b == null || b.Length != n) throw new UxException(f.Name + " can't be read whole");
                    h.TransformBlock(b, 0, n, null, 0);
                }
                h.TransformFinalBlock(new byte[0], 0, 0);
                return UxBin.Hex(h.Hash);
            }
        }

        // ------------------------------------------------------------------------------------------------ the result's checks

        static readonly Regex KindRx = new Regex(@"^Beta_(?:([A-Za-z]+)_)?Track_Slot_?\d*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// key = value lines as the client reads a mod.ini (BikeMods.ParseIni).
        internal static Dictionary<string, string> ParseIni(string text)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                string l = raw.Trim().TrimStart('﻿');
                if (l.Length == 0 || l[0] == ';' || l[0] == '#' || l[0] == '[') continue;
                int e = l.IndexOf('='); if (e <= 0) continue;
                string v = l.Substring(e + 1).Trim();
                if (v.Length >= 2 && v[0] == '"' && v[v.Length - 1] == '"') v = v.Substring(1, v.Length - 2);
                d[l.Substring(0, e).Trim().ToLowerInvariant()] = v;
            }
            return d;
        }

        /// What is wrong with a converted track's folder (empty: nothing): the rules the client lists a custom track by (TrackMods.Check
        /// and KindOf: one complete <stem>.dx9.* set, a level name the core takes, a database that lists a package and covers the package
        /// file, a scene with a Base section; UxPackage.Rules re-reads the files), a mod.ini the client reads as a supercross track (a
        /// freestyle arena: a free-ride track in a Beta_Fmx slot; a national: a national in a Beta_Nat slot) with its picture, and every file
        /// as sha256.txt and the builder's result say.
        /// supercrossCourse (UxCommon.IsSupercrossCourse: the Loading Compound Race): a national slot whose mod.ini says kind = supercross.
        /// waypoint (UxCommon.IsWaypointTrack: a waypoint race): a national slot whose mod.ini says kind = waypoint.
        public static List<string> CheckTrack(string folder, UxBuildResult built = null, bool freeRide = false, bool national = false, bool supercrossCourse = false, bool waypoint = false)
        {
            string token = freeRide ? "fmx" : national ? "nat" : "sx";
            string iniKind = freeRide ? "freeride" : national && waypoint ? "waypoint" : national && !supercrossCourse ? "national" : "supercross";
            var probs = new List<string>();
            if (!Directory.Exists(folder)) { probs.Add("no folder was written"); return probs; }
            try
            {
                probs.AddRange(UxPackage.Rules(folder));
                string stem = freeRide ? FreeRideSlotStem : national ? NationalSlotStem : SlotStem;
                foreach (string kind in UxCommon.SlotFileKinds)
                {
                    string p = Path.Combine(folder, UxCommon.SlotFileName(stem, kind));
                    if (!File.Exists(p)) probs.Add(Path.GetFileName(p) + " is missing");
                    else if (new FileInfo(p).Length <= 0) probs.Add(Path.GetFileName(p) + " is empty");
                }
                var kind2 = KindRx.Match(stem);
                if (!kind2.Success || !string.Equals(kind2.Groups[1].Value, token, StringComparison.OrdinalIgnoreCase)) probs.Add(stem + " is not a " + (freeRide ? "freestyle" : national ? "national" : "supercross") + " slot name");
                if (built != null && built.slot != stem) probs.Add("the track was built as " + built.slot + ", not " + stem);
                // mod.ini
                string ini = Path.Combine(folder, UxPackage.MOD_INI);
                if (!File.Exists(ini)) probs.Add("mod.ini is missing");
                else
                {
                    var kv = ParseIni(File.ReadAllText(ini, Encoding.UTF8));
                    if (!kv.TryGetValue("name", out string name) || string.IsNullOrWhiteSpace(name)) probs.Add("mod.ini has no name");
                    if (!kv.TryGetValue("kind", out string kind) || kind.Trim().ToLowerInvariant() != iniKind) probs.Add("mod.ini does not say kind = " + iniKind);
                    if (!kv.TryGetValue("thumbnail", out string thumb) || string.IsNullOrWhiteSpace(thumb) || thumb.IndexOfAny(new[] { '/', '\\' }) >= 0 || !File.Exists(Path.Combine(folder, thumb.Trim())))
                        probs.Add("mod.ini's thumbnail is missing");
                }
                // preview.png: a PNG
                string png = Path.Combine(folder, UxPackage.PREVIEW);
                if (!File.Exists(png)) probs.Add("preview.png is missing");
                else
                {
                    var head = new byte[8]; int n;
                    using (var f = File.OpenRead(png)) n = f.Read(head, 0, 8);
                    if (n != 8 || head[0] != 0x89 || head[1] != 'P' || head[2] != 'N' || head[3] != 'G' || head[4] != 0x0D || head[5] != 0x0A || head[6] != 0x1A || head[7] != 0x0A) probs.Add("preview.png is not a PNG picture");
                }
                // sha256.txt and the builder's list: every file is on the disk as it was written
                string list = Path.Combine(folder, UxPackage.SHA256);
                var listed = new Dictionary<string, string>(StringComparer.Ordinal);
                if (!File.Exists(list)) probs.Add("sha256.txt is missing");
                else
                    foreach (string line in File.ReadAllText(list, Encoding.UTF8).Split('\n'))
                    {
                        if (line.Trim().Length == 0) continue;
                        int star = line.IndexOf(" *", StringComparison.Ordinal);
                        if (star != 64) { probs.Add("sha256.txt does not read"); break; }
                        listed[line.Substring(star + 2).Trim()] = line.Substring(0, 64);
                    }
                var onDisk = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string f in Directory.GetFiles(folder))
                {
                    string n = Path.GetFileName(f);
                    if (n == UxPackage.SHA256 || n == ManifestName) continue;
                    onDisk[n] = UxBin.Sha256File(f);
                }
                if (Directory.GetDirectories(folder).Length > 0) probs.Add("the folder holds another folder");
                foreach (var kv in onDisk) if (!listed.TryGetValue(kv.Key, out string sha) || sha != kv.Value) probs.Add(kv.Key + " is not as sha256.txt lists it");
                foreach (var kv in listed) if (!onDisk.ContainsKey(kv.Key)) probs.Add(kv.Key + " is listed in sha256.txt and missing");
                if (built != null)
                {
                    foreach (var f in built.files) if (!onDisk.TryGetValue(f.name, out string sha) || sha != f.sha256) probs.Add(f.name + " is not as the converter wrote it");
                    if (built.files.Count != onDisk.Count) probs.Add("the folder holds " + onDisk.Count + " files, the converter wrote " + built.files.Count);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is UxException || e is AliveImportException) { probs.Add("the track's files do not read (" + e.Message + ")"); }
            return probs;
        }

        // ------------------------------------------------------------------------------------------------ the manifest

        // The manifest stays in the track's folder, which players zip and share: it names the disc image (or the disc folder) and the kind
        // of Reflex library, and never where they are (a path under the user's folder carries the user's name).
        static string LastName(string path)
        {
            try { return Path.GetFileName((path ?? "").TrimEnd('/', '\\')) ?? ""; }
            catch (ArgumentException) { return ""; }
        }
        static string LibraryKind(IUxLibrary library) => library is UxDirectoryLibrary d ? (d.IsExtracted ? "game library" : "original install") : "library";

        static JObj Manifest(UntamedTrackSource src, UxLevelRow lv, UxBuildResult built, List<(string name, long bytes, string sha256)> installed, JObj hashes,
                             IUxLibrary library, bool tested, UxTrackOptions o)
        {
            var k = src.known;
            var files = new List<object>();
            foreach (var f in installed) files.Add(new JObj().Set("name", f.name).Set("bytes", f.bytes).Set("sha256", f.sha256));
            var source = new JObj().Set("game", "MX vs ATV Untamed (Xbox 360)").Set("title_id", TitleId.ToString("X8", CultureInfo.InvariantCulture))
                .Set("from", LastName(src.volume.origin)).Set("form", src.volume is DiscVolume ? "disc image" : "extracted disc folder")
                .Set("level", k.level).Set("race_line", k.TdfName).Set("sha256", hashes);
            return new JObj().Set("version", 1L).Set("importer", ImporterVersion).Set("converter", UxBuildTrack.PORT).Set("converter_reference", UxBuildTrack.REFERENCE_TOOL_MD5)
                .Set("level", k.level).Set("short", k.shortName).Set("name", k.name).Set("menu_name", UxPackage.MenuName(lv)).Set("kind", k.Kind).Set("slot", built.slot)
                .Set("source", source)
                .Set("library", new JObj().Set("base", o.national ? o.baseLevel : UxStock.DEFAULT_STOCK_LEVEL).Set("from", LibraryKind(library)))
                .Set("options", o.Record(lv))
                .Set("tested_build", tested)
                .Set("assets", (long)built.assets).Set("package_bytes", built.packageBytes)
                .Set("imported_utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))
                .Set("files", files);
        }

        /// The manifest of an imported track's folder (null: none, or it does not read).
        public static JObj ReadManifest(string trackFolder)
        {
            try
            {
                string p = Path.Combine(trackFolder, ManifestName);
                if (!File.Exists(p)) return null;
                var m = UxJson.ParseUtf8(File.ReadAllBytes(p)) as JObj;
                return m != null && m.Get("importer") is string s && s.StartsWith("untamed-import/", StringComparison.Ordinal) && m.Get("files") is List<object> ? m : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is UxException || e is FormatException || e is ArgumentException) { return null; }
        }

        /// A file the desktops write into a folder by themselves: .DS_Store and AppleDouble "._x" (macOS), Thumbs.db and desktop.ini
        /// (Windows). Only these go with a replaced track unasked; any other name, dot names included, is the player's.
        static bool IsDesktopFile(string name) => string.Equals(name, ".DS_Store", StringComparison.OrdinalIgnoreCase) || name.StartsWith("._", StringComparison.Ordinal)
                                                  || string.Equals(name, "Thumbs.db", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase);

        /// A track imported before may be replaced: its manifest reads, every file it lists is there unchanged and the folder holds
        /// nothing else: no folder (or link) at all, no file but the desktops' own (IsDesktopFile). Throws with the reason otherwise:
        /// what the player put there is theirs, and the replaced folder is deleted whole.
        static void RequireUnchanged(string dest, string shown, CancellationToken cancel)
        {
            var m = ReadManifest(dest);
            string hint = "; move or delete that folder to import the track again";
            if (m == null) throw new UxException(shown + " has an import manifest that does not read" + hint);
            var listed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (object x in (List<object>)m.Get("files"))
            {
                var f = x as JObj; string name = f?.Get("name") as string, sha = f?.Get("sha256") as string;
                if (name == null || sha == null || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name == "." || name == "..") throw new UxException(shown + " has an import manifest that does not read" + hint);
                listed[name] = sha;
            }
            string folder = Directory.GetDirectories(dest).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).FirstOrDefault();
            if (folder != null) throw new UxException(shown + " holds a folder the importer did not write (" + folder + ")" + hint);
            foreach (string f in Directory.GetFiles(dest))
            {
                cancel.ThrowIfCancellationRequested();
                string n = Path.GetFileName(f);
                if (n == ManifestName || IsDesktopFile(n)) continue;
                if (!listed.TryGetValue(n, out string sha)) throw new UxException(shown + " holds a file the importer did not write (" + n + ")" + hint);
                if (UxBin.Sha256File(f) != sha) throw new UxException(shown + " was changed since it was imported (" + n + ")" + hint);
            }
        }

        /// Windows: a folder with an open file can't be moved. The track to replace is asked for that now, before the stadium is converted
        /// (Publish would find it only when the new track is moved in): what holds its files is let go of first (LibraryFiles: the game's own
        /// readers - a track ridden since the game started keeps its packages open -, another Open Reflex game), a program holding one for a
        /// moment is waited for, and any other program that keeps one is named.
        static void RequireFree(string dest, string shown)
        {
            if (Path.DirectorySeparatorChar != '\\') return;
            try { LibraryFiles.RequireFree(dest, shown); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { throw new UxException(e.Message, e); }
        }

        // ------------------------------------------------------------------------------------------------ folders

        // (ChildIgnoreCase, IsLink, Destination and DestinationProblem: UntamedImporter.cs, the scan asks them too)

        /// Moves a folder (the same volume). A file another program holds for a moment (a virus scanner on files just written) is waited
        /// for; inUse: the message when it stays held.
        static void MoveFolder(string from, string to, string inUse)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { Directory.Move(from, to); return; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    if (attempt < 5) { Thread.Sleep(120 * (attempt + 1)); continue; }
                    if (inUse != null) throw new UxException(inUse + " (" + e.Message + ")", e);
                    throw;
                }
            }
        }

        /// Removes a folder and what it holds; false when something of it stays (a file in use). Never through a link (DeleteTree).
        static bool DeleteFolder(string dir)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return true;
                    DeleteTree(dir);
                    if (!Directory.Exists(dir)) return true;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                Thread.Sleep(100 * (attempt + 1));
            }
            return !Directory.Exists(dir);
        }

        /// A folder or file the file system marks as a reparse point: a symbolic link, a junction, a mounted volume.
        static bool IsReparse(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

        /// Removes a folder file by file, walking it by hand: a link in it (a junction, a symbolic link to a folder or a file) is removed
        /// itself and never entered, so nothing outside the folder is deleted or changed (the read-only attribute is cleared only on
        /// the folder's own files). Throws what the file system throws (a file in use).
        static void DeleteTree(string dir)
        {
            if (IsReparse(dir))
            {
                try { Directory.Delete(dir); }                                      // (not recursive: the link alone)
                catch (IOException) when (Path.DirectorySeparatorChar != '\\') { File.Delete(dir); }   // (a link is a file to unlink there)
                return;
            }
            foreach (string d in Directory.GetDirectories(dir)) DeleteTree(d);
            foreach (string f in Directory.GetFiles(dir))
            {
                var a = File.GetAttributes(f);
                // (a link to a file: deleted as the link; its attributes may be the target's)
                if ((a & FileAttributes.ReadOnly) != 0 && (a & FileAttributes.ReparsePoint) == 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                File.Delete(f);
            }
            var own = File.GetAttributes(dir);
            if ((own & FileAttributes.ReadOnly) != 0) File.SetAttributes(dir, own & ~FileAttributes.ReadOnly);
            Directory.Delete(dir);
        }

        static void Publish(string stage, string outDir, string untamed, string dest, string shortName, bool replacing, string shown)
        {
            Directory.CreateDirectory(untamed);
            string aside = null;
            if (replacing)
            {
                aside = Path.Combine(stage, PreviousName, shortName);
                Directory.CreateDirectory(Path.Combine(stage, PreviousName));
                DeleteFolder(aside);
                try { LibraryFiles.MoveFolder(dest, aside, shown); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { throw new UxException(e.Message, e); }
            }
            try { MoveFolder(outDir, dest, null); }
            catch
            {
                if (aside != null) { try { MoveFolder(aside, dest, null); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is UxException) { } }   // (RemoveStaging tries again)
                throw;
            }
            if (aside != null) DeleteFolder(aside);
        }

        /// A staging folder's replaced tracks go back where they were (when nothing is there now); true when none is left in it.
        static bool Recover(string tracksFolder, string stage, Action<string> log)
        {
            string previous = Path.Combine(stage, PreviousName);
            if (!Directory.Exists(previous)) return true;
            bool clean = true;
            foreach (string old in Directory.GetDirectories(previous))
            {
                string untamed = ChildIgnoreCase(tracksFolder, TracksSubfolder) ?? Path.Combine(tracksFolder, TracksSubfolder);
                string dest = ChildIgnoreCase(untamed, Path.GetFileName(old)) ?? Path.Combine(untamed, Path.GetFileName(old));
                if (Directory.Exists(dest) || File.Exists(dest)) continue;            // (the new track got in: the old one goes with the staging folder)
                try
                {
                    Directory.CreateDirectory(untamed);
                    MoveFolder(old, dest, null);
                    log("[untamed] put back " + Rel(Path.GetFileName(old)));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { clean = false; log("[untamed] " + old + " could not be put back: " + e.Message); }
            }
            return clean;
        }

        /// The import's own staging folder goes, however the import ended (a replaced track that could not be put back keeps it).
        static void RemoveStaging(string tracksFolder, string stage, Action<string> log)
        {
            try
            {
                if (!Directory.Exists(stage)) return;
                if (!Recover(tracksFolder, stage, log)) return;
                if (!DeleteFolder(stage)) log("[untamed] the staging folder " + stage + " could not be removed; the next import removes it");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { log("[untamed] the staging folder " + stage + ": " + e.Message); }
        }

        static readonly Regex StagingRx = new Regex("^" + Regex.Escape(StagingPrefix) + "[0-9a-f]{8}$", RegexOptions.CultureInvariant);

        /// The staging folders of imports that did not end (a crash, the power): removed, a replaced track in them put back first. One
        /// whose lock is held belongs to an import that is running (another client on the same folder) and stays.
        public static int CleanStaging(string tracksFolder, Action<string> log = null)
        {
            log = log ?? (s => { });
            int removed = 0;
            if (string.IsNullOrEmpty(tracksFolder) || !Directory.Exists(tracksFolder)) return 0;
            foreach (string dir in Directory.GetDirectories(tracksFolder))
            {
                if (!StagingRx.IsMatch(Path.GetFileName(dir)) || IsLink(dir)) continue;
                string lockPath = Path.Combine(dir, LockName);
                bool free;
                try { using (new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } free = true; }
                catch (FileNotFoundException) { free = true; }
                catch (DirectoryNotFoundException) { continue; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { free = false; }
                if (!free) { log("[untamed] " + dir + " belongs to an import that is running: left"); continue; }
                try
                {
                    if (!Recover(tracksFolder, dir, log)) continue;
                    if (DeleteFolder(dir)) { removed++; log("[untamed] removed the staging folder an earlier import left: " + dir); }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { log("[untamed] " + dir + ": " + e.Message); }
            }
            return removed;
        }

        // ------------------------------------------------------------------------------------------------ space and path lengths

        /// What an imported track takes on the disk: a stadium or arena estimated from its disc package (the 18 measured: 0.87 to 1.24 times
        /// its size); a national or freestyle world from its measured track (NationalMb: its seven files, 54 - 124 MB, rounded up to 5 MB plus 5 MB), whose
        /// package is 1.06 to 2.7 times the disc package, set by the heightfield's size (2,048 or 4,096 px) more than by the disc.
        public static long EstimatedBytes(UntamedKnown k)
        {
            if ((k.National || k.World) && NationalMb.TryGetValue(k.shortName, out int mb)) return (long)mb << 20;
            if (!k.HasRaceLine) return 20L << 20;          // the loading compound: 13.3 MB measured (its 2,048 px heightfield), rounded up + 5 MB
            return (long)(k.sizes[2] * 1.25) + (4L << 20);
        }
        /// A national's, freestyle world's or extra track's installed size in MB (measured on the tested build, its files, rounded up to the next 5 MB plus 5 MB).
        static readonly Dictionary<string, int> NationalMb = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            { "sutherlin", 75 }, { "clearwater", 75 }, { "coyoteridge", 130 }, { "crawley", 70 }, { "crawleyb", 70 }, { "delsol", 75 }, { "greenfield", 75 },
            { "kittery", 75 }, { "lakewood", 70 }, { "pinelakes", 115 }, { "splitoak", 120 }, { "splitoakb", 120 },
            { "sutherlin-fmx", 60 }, { "clearwater-fmx", 65 }, { "delsol-fmx", 65 }, { "coyoteridge-fmx", 60 },       // measured 54.1, 58.4, 55.1, 53.9 MB (the boundary, section 8)
            // the extra tracks (their converter check builds, 2026-12-13: 31.6 - 121.1 MB)
            { "delsol-sm", 70 }, { "clearwater-sm", 70 }, { "crawley-sm", 65 }, { "greenfield-sm", 70 }, { "pinelakes-sm", 70 }, { "splitoak-sm", 115 }, { "coyoteridge-opx", 125 }, { "sutherlin-opx", 130 }, { "kittery-opx", 115 }, { "lakewood-opx", 125 }, { "lakewood-opx1", 115 }, { "pinelakes-opx", 110 }, { "kittery-wp", 125 }, { "delsol-wp", 100 }, { "sutherlin-wp", 110 }, { "greenfield-wp", 90 }, { "splitoak-wp", 85 }, { "pinelakes-road", 110 }, { "pinelakes-road-down", 110 }, { "pinelakes-lake", 110 }, { "pinelakes-lake-right", 110 }, { "splitoak-road-right", 90 }, { "splitoak-road-left", 90 }, { "greenfield-trail-wp", 125 }, { "clearwater-oval", 70 }, { "crawley-oval", 60 }, { "compound-race", 40 },
            { "delsol-fr", 75 }, { "sutherlin-fr", 80 }, { "clearwater-fr", 80 }, { "coyoteridge-fr", 75 }, { "crawley-fr", 70 }, { "greenfield-fr", 70 }, { "kittery-fr", 80 }, { "lakewood-fr", 70 }, { "pinelakes-fr", 75 }, { "splitoak-fr", 60 },
        };

        /// The bytes an import of these stadiums needs free in the tracks folder's volume: the tracks, one work store and one staged track.
        public static long NeededBytes(IEnumerable<UntamedKnown> tracks) => StagingBytes + (tracks ?? new UntamedKnown[0]).Sum(EstimatedBytes);

        static long? DefaultFreeBytes(string folder)
        {
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(folder));
                if (string.IsNullOrEmpty(root)) return null;
                var d = new DriveInfo(root);
                return d.IsReady ? d.AvailableFreeSpace : (long?)null;
            }
            catch (Exception) { return null; }
        }

        static string Mb(long bytes) => ((bytes + (1 << 20) - 1) >> 20).ToString(CultureInfo.InvariantCulture) + " MB";

        static void CheckFreeSpace(string tracksFolder, List<UntamedTrackSource> chosen, UntamedImportOptions options)
        {
            long? free = (options.freeBytes ?? DefaultFreeBytes)(tracksFolder);
            if (free == null) return;
            long need = NeededBytes(chosen.Select(t => t.known));
            if (free.Value < need)
                throw new UntamedImportException("Not enough free disk space for " + chosen.Count + (chosen.Count == 1 ? " track" : " tracks") + " in " + tracksFolder + ": about " + Mb(need) +
                                                 " are needed (" + Mb(StagingBytes) + " of it only while importing), " + Mb(free.Value) + " are free. Free some space or choose fewer tracks.");
        }

        /// Windows: every path the import writes (the work store below the staging folder, the published files) fits in 260 characters.
        static void CheckPathLengths(string tracksFolder, string stage)
        {
            if (Path.DirectorySeparatorChar != '\\') return;
            int longestShort = KnownTracks.Max(k => k.shortName.Length);
            int staged = Path.Combine(stage, WorkName).Length + 1 + WorkPathBudget;
            int longestStem = Math.Max(SlotStem.Length, Math.Max(FreeRideSlotStem.Length, NationalSlotStem.Length));
            int published = Path.Combine(tracksFolder, TracksSubfolder).Length + 1 + longestShort + 1 + longestStem + ".dx9.database.tmp".Length;
            int aside = Path.Combine(stage, PreviousName).Length + 1 + longestShort + 1 + longestStem + ".dx9.database".Length;
            if (Math.Max(staged, Math.Max(published, aside)) >= 260)
                throw new UntamedImportException("The client folder is too deeply nested for the tracks' files (" + tracksFolder + "); move the client to a shorter path, such as " + ReflexPaths.ShortFolderExample(tracksFolder));
        }
    }
}
