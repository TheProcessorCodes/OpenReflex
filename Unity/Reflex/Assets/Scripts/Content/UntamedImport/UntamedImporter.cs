// MX vs ATV Untamed (Xbox 360): finds the tracks of the player's own Untamed disc in what they point it at (the disc image, or the folder
// the disc was extracted into: the one holding Database and AI) and checks each against the supported disc: the four
// Database/<level>.xenon.{level,database,package,scene} files and the race line AI/<level>-<mode>.tdf07 (a national's B line: -nat1) by
// size, then the SHA-256 of the files the converter reads whole (database, scene, tdf07: about 125 MB for the 34 tracks; the .package hash
// is kept for the import). The tracks are the 10 supercross, 2 EnduroCross and 2 Minimoto stadiums, the 4 freestyle arenas (free ride) and
// the 12 outdoor nationals (Crawley Creek and Split Oak with both race lines) and the 4 outdoor freestyle worlds (free ride on a national's
// world: their own short name <national>-fmx and race line -fmx.tdf07) the Python Untamed converter (the reference) builds, then the
// extra tracks of the C# converter on those levels: the 10 free ride maps (a whole world), the 6 supermoto and 6 opencross courses, the
// waypoint races (Untamed's 5 and 7 authored runs), the 2 authored laps and the loading compound's race (each with its own short name and
// race line, or the template line an authored track's own is made from; a free ride map also checks its world's other race lines), into
// custom tracks (Mods/Tracks/Untamed/<short>-v<n> when installed by hand, <short> when the client imported them;
// core/plan/UNTAMED_TRACKS.md, core/plan/UNTAMED_NATIONALS.md); a track converted before is found there by its folder name. A track is
// known by its short name: the two race lines of a national share a level. The disc readers are the Alive importer's (AliveContainers.cs).
// Reference: tools/formats/untamed_disc.py (prints the table rows of a disc; a track may have one row per disc revision).
// Pure C# (System only): no Python, no native code. The scan writes nothing; the import is UntamedImporter.Import.cs (the other part of
// this class: it needs the converter, the scan does not).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// A track of the supported disc: its files' sizes and the SHA-256 of the files the converter reads. shortName is its identity (the A and
    /// B lines of a national share the level and its four files).
    public sealed class UntamedKnown
    {
        public readonly string level, shortName, mode, name;
        /// The race line's file name in AI ("Norton_STADIUM-sx.tdf07"; a national's B line "Crawley_Creek_WORLD-nat1.tdf07"); null for the
        /// loading compound, which has none (its sizes[4] is 0 and tdfSha256 null).
        public readonly string tdf;
        /// .xenon.level, .database, .package, .scene, then the .tdf07
        public readonly long[] sizes;
        public readonly string databaseSha256, sceneSha256, tdfSha256, packageSha256;
        /// The converter's row (UxCommon.Level) when it is not the short name: Del Sol Free Ride is the converter's delsol-fr-ruts.
        public readonly string build;
        /// The other race lines of the disc's AI folder the build reads besides tdf (file, size, SHA-256), checked as tdf is: a free ride
        /// map reads its world's national, supermoto, opencross and waypoint lines (UxFrLines.Events). Empty for every other track.
        public readonly (string file, long size, string sha256)[] also;
        public UntamedKnown(string level, string shortName, string mode, string name, string tdf, long l, long d, long p, long s, long tdfBytes, string databaseSha256, string sceneSha256, string tdfSha256, string packageSha256,
                            string build = null, (string file, long size, string sha256)[] also = null)
        {
            this.level = level; this.shortName = shortName; this.mode = mode; this.name = name; this.tdf = tdf; sizes = new[] { l, d, p, s, tdfBytes };
            this.databaseSha256 = databaseSha256; this.sceneSha256 = sceneSha256; this.tdfSha256 = tdfSha256; this.packageSha256 = packageSha256;
            this.build = build ?? shortName; this.also = also ?? new (string, long, string)[0];
        }
        /// Supercross, EnduroCross or Minimoto (both race as supercross: Reflex has neither race), Freestyle (a free-ride track: Reflex
        /// has no freestyle event for custom tracks), National (an outdoor national: Beta_Nat_Track_Slot_1), Free Ride Map (a whole world),
        /// Supermoto, Opencross, Waypoint Race (Reflex's WaypointRace), Oval (an authored lap) or Race (the loading compound's race).
        public string Kind => mode == "ec" ? "EnduroCross" : mode == "mm" ? "Minimoto" : mode == "fmx" ? "Freestyle" : mode == "nat" ? "National" : mode == "ui" ? "Free Ride"
                              : mode == "fr" ? "Free Ride Map" : mode == "sm" ? "Supermoto" : mode == "opx" ? "Opencross" : mode == "wp" ? "Waypoint Race" : mode == "oval" ? "Oval"
                              : mode == "race" ? "Race" : "Supercross";
        /// A freestyle arena, the loading compound or a free ride map: installed as a free-ride track (Beta_Fmx_Track_Slot_1, mod.ini kind
        /// freeride), listed under FREE RIDE only, never as a race.
        public bool FreeRideOnly => mode == "fmx" || mode == "ui" || mode == "fr";
        /// Untamed's loading compound (UI_Indoor): no race line on the disc.
        public bool HasRaceLine => tdf != null;
        /// An outdoor freestyle world (mode fmx on a *_WORLD level: its national's world, UxCommon.FmxWorldLevels) or a free ride map (the
        /// whole world, on the freestyle world machinery: UxCommon.FrWorldLevels).
        public bool World => mode == "fmx" && level.EndsWith("_WORLD", StringComparison.OrdinalIgnoreCase) || mode == "fr";
        /// An outdoor national, or a race of the converter's national build (a supermoto, opencross or waypoint course, an authored lap, the
        /// loading compound's race): installed in Beta_Nat_Track_Slot_1 (mod.ini kind national; the compound's race: supercross).
        public bool National => mode == "nat" || IsExtraRace;
        /// A race on a level the other tracks already use, with a race line of its own: a supermoto, opencross or waypoint course, an
        /// authored lap or the loading compound's race (UxCommon.EventLevels).
        public bool IsExtraRace => mode == "sm" || mode == "opx" || mode == "wp" || mode == "oval" || mode == "race";
        public string TdfName => tdf;
    }

    /// One track found in the player's sources.
    public sealed class UntamedTrackSource
    {
        public UntamedKnown known;
        public Volume volume;
        /// The volume's folder of the level files ("Database", "<folder>/Database") and of the AI folder ("" = the volume's root; null = none).
        public string directory, root;
        /// Why it can't be used (null: it is the supported disc's).
        public string problem;
        /// The custom track converted from it before, relative to Mods/Tracks ("Untamed/norton-v3"; null: none).
        public string installed;
        /// The track this importer made of it before ("Untamed/norton": the folder with its import manifest; null: none). Import replaces
        /// it only when asked (a re-import).
        public string imported;
        /// The track imported before was made by an older converter and its files are not those this one writes (the client's screen
        /// sets it: UntamedImporter.Outdated): importing it again updates it.
        public bool outdated;
        /// The copies installed by hand ("Untamed/norton-v3" ...): the importer never changes or removes them.
        public List<string> handInstalled = new List<string>();
        /// Why the import can't write this stadium's folder Mods/Tracks/Untamed/<short> (null: it can): something of the player's own is
        /// there (a folder without the import manifest, a file, a link). UntamedImporter.DestinationProblem: the import's own test.
        public string inTheWay;
        public long bytes;
        public bool Ok => problem == null;
        public string Label => known.name;
    }

    /// The tracks found in the player's sources. Keeps the sources open until disposed.
    public sealed class UntamedSources : IDisposable
    {
        public readonly List<UntamedTrackSource> tracks = new List<UntamedTrackSource>();
        public readonly List<Volume> volumes = new List<Volume>();
        /// One line per source read ("mxvsatvuntamed.iso  ·  disc image, game partition  ·  title 545107DE").
        public readonly List<string> sources = new List<string>();
        public readonly List<string> warnings = new List<string>();
        /// The disc's other stadium and world levels (none on the supported disc): not converted. UntamedImporter.UnsupportedName gives the
        /// track's name for the player.
        public readonly List<string> unsupported = new List<string>();
        /// The disc's trophy trucks and buggies (UntamedImporter.FindVehicles), read from vehicleDisc (its volume is one of volumes);
        /// vehiclesProblem: why none could be read (null: read, or no disc among the sources).
        public readonly List<UntamedVehicleSource> vehicles = new List<UntamedVehicleSource>();
        public UxDisc vehicleDisc; public string vehiclesProblem;
        public IEnumerable<UntamedTrackSource> Ready => tracks.Where(t => t.Ok);
        public void Dispose() { foreach (var v in volumes) v.Dispose(); volumes.Clear(); }
    }

    public static partial class UntamedImporter
    {
        public const uint TitleId = 0x545107DE;
        /// The Mods/Tracks subfolder the converted tracks are installed in (one folder per track, named by its short name).
        public const string TracksSubfolder = "Untamed";
        /// The import manifest in a track folder this importer made (UntamedImporter.Import): what tells its folders from hand-installed ones.
        public const string ManifestName = "untamed-import.json";

        static readonly string[] Suffixes = { "level", "database", "package", "scene" };

        // The supported disc (title 545107DE, media id 76BBD0C5, disc 1 of 1): tools/formats/untamed_disc.py --csharp. Names: MX07Tables' Free
        // Ride names of the locations. Another revision of the disc: its rows added after these (Scan takes the first row a level's files match).
        public static readonly UntamedKnown[] KnownTracks =
        {
            new UntamedKnown("Norton_STADIUM", "norton", "sx", "Norton Coliseum", "Norton_STADIUM-sx.tdf07", 307, 66021, 48893290, 912028, 404948,
                "be835daf32926f2a2aecbf23cb3fb85f7ba51c4841607baabcfee86778f0b834", "7ccdd1c0ff03e76b4fcd81e20cd083ca38e42fd4c038df2b95b7c17c23db4cde", "a4af44e18a42b4f6b6fdbae4997c34385d42d42826d373fb7f168f4395da8f1b", "d5faccbb356a79f0bd60ed34699b11dc3d261aa5bce7c8af74c3885bbcefa5c2"),
            new UntamedKnown("Capital_City_STADIUM", "capitalcity", "sx", "Capital City Stadium", "Capital_City_STADIUM-sx.tdf07", 313, 68261, 49316350, 1079600, 538236,
                "495687e297cec0af4c8d2ac94492a74363bed32a1eb6f6ad01d6538a82d3069d", "db3dab2f1b0d36fc845a8c29cd6743831b2c415bf0961a5b43ed32d44aeba824", "2f5253c344cc94d0beda198b2a45b554d657c3834c47493ebc9ddded7c622ca5", "bc32d6244a9647c957c7b10649cf1c2450ee5f2b39eba3dc39e71fdb4e3d1e51"),
            new UntamedKnown("Columbus_STADIUM", "columbus", "sx", "Columbus Stadium", "Columbus_STADIUM-sx.tdf07", 313, 63691, 51744097, 1204144, 591904,
                "774318fe460b3f2daa52e971ffdf72438081a201e4c443085b908eb62fbb3ca2", "02dbd3ca6af6ffa9075745921184822021fd8fdf2b6e5e1882e91150a0279b95", "9dc81b9763d8b29f134ea89f6d49b8118a5ed1336d9849d3b0a0356996af1c95", "a629400ff7924470634fd4d1d3f12212289893954ea7c40f609791fc1906e7e8"),
            new UntamedKnown("Denton_STADIUM", "denton", "sx", "Denton Stadium", "Denton_STADIUM-sx.tdf07", 305, 56435, 48152892, 922050, 549568,
                "25c9e5525c04efe3977853fe81466a07b426b2b0e5fe41a324014b0354240988", "e28fb7445bec0e289eb61f4f7f0d9b0226c4395e0bd126d931fdfc033514a9a2", "8d106c2b2a7688d78158b292b60d88743512586d443f0844177e56d96938c609", "3904633977b382e81887aa01dc610247e66af47c9f4066d7acdf4f86139fba14"),
            new UntamedKnown("HarrisPark_STADIUM", "harrispark", "sx", "Harris Park Stadium", "HarrisPark_STADIUM-sx.tdf07", 310, 68871, 53568303, 988303, 487500,
                "9ae65d2a64e4791c8db1cec79042164e08c1ec66d6bbbcc40f079776d1781c3f", "0390dcf44c47c13607c9735cfc77399b11d7f0761db93b73dd42015832dc493d", "a9019e59aede3e10807af8cbc4f6a04b4c3eb0ea6de239611575a18fa7545bed", "16e3576793c59611647ae9482596c4dc4a853c5a46dc98083a2f7fb243059e5a"),
            new UntamedKnown("Foothills_STADIUM", "foothills", "sx", "Foothills Stadium", "Foothills_STADIUM-sx.tdf07", 308, 66609, 50497442, 1175611, 566816,
                "e7f399bb4e2d53b050df701b30c59ef7650fed94b77319eae10f7c577099470c", "521350560d82eb525cf2673313b3564f900d6612bd98474f64c2c10bcf36bc40", "3ec787db268072fbb635327953917c89c63fcb1bdec74cfc13079e7f452d2e5b", "81532dc78e5efaf234bf04b757ffb2778ef4b298c3f26edeb0f34b2c1baa72bf"),
            new UntamedKnown("WestStone_STADIUM", "weststone", "sx", "West Stone Gardens Stadium", "WestStone_STADIUM-sx.tdf07", 312, 60704, 40851598, 1196477, 665032,
                "23c383e5d293097503589ce57eeb9a9d18adf2eab83c3a91c90aca6abfafe583", "e780c56ca86a13dd199a98627b63e14b088a4a186d800f7ee839d1ca0034eced", "ce31b7e0216c97b6d45ed938b079832696be5614ab4faa3f7be7193be3da6e43", "b1b86c6067e8b31c626f791437069cc22b7ea026e6cb21237be6933dc47788e7"),
            new UntamedKnown("Jefferson_STADIUM", "jefferson", "sx", "Jefferson Stadium", "Jefferson_STADIUM-sx.tdf07", 313, 59595, 50990309, 975929, 506404,
                "5d63a00c08e04bbca4acdc0105ae96b801bf9fa9410987ff4ec7ec48b394fb95", "b6f8291dc9fe2b590c7423af4382221c06b9b7ce07dd2814a078e142a03e969f", "8181b4f85eee9ab065dbee1f502214cb169e472b276c9896341ece393107f52b", "eedecf7359503c3c5029abe244e37ae3d60e14e0343bba13afa82f5eddacfebf"),
            new UntamedKnown("Wilford_STADIUM", "wilford", "sx", "Wilford Stadium", "Wilford_STADIUM-sx.tdf07", 308, 56939, 55426903, 714495, 369320,
                "99319ac7f4cb79c03c91dc9597c08d8fc8a4f7a5656720fff3af45954353c530", "52a999acd7faf5befc08d07c48e33efc02e78e7db220c99c41a4ee5f81cde4c4", "94157e140d0b7b0821fbef4a225a8c78c78829f967486a4b7dea67327f561fcd", "dd8270f7ef91e92522f6a6c90d182a6826f03d041ce7db03315d0ba2a445b1b2"),
            new UntamedKnown("BridgePort_STADIUM", "bridgeport", "sx", "Bridgeport Stadium", "BridgePort_STADIUM-sx.tdf07", 315, 65983, 60636019, 1016797, 564432,
                "9bc371a90de6f03d0b50f4e4536864e69071096fa6774c46d87b6adc0bec97e6", "d46b34ead663ee16d8bf02f4f0dbe59f545149088b200625de2b4baa67b55abf", "5f7b93202620831c951ca37c780ac861a449513465e541f5d30b0d10c646853f", "a2c13eb01eb0cedf3f6fb0b426995c5c25fc8e1ab8245422da8abd364cf3d9f1"),
            new UntamedKnown("Fairview_STADIUM", "fairview", "ec", "Fairview Arena", "Fairview_STADIUM-ec.tdf07", 268, 45876, 35547290, 533481, 356848,
                "74d304227915978a9efd4a0b32560aa5b8d44845c2da97e85aef53c976062478", "3f5459b1ae8b03d003f1fff437f10065d1ab9ae5433060586a26b60da3ec1f9b", "5def8c031d4f5eeb407fd5cd24689d1705d7cffe18264740826d070fa68c3b46", "77b9201a470ef6bb145b8f56898d4d3780e9f5a5f5d4f9250840b12b92f5e5f6"),
            new UntamedKnown("Lincoln_STADIUM", "lincoln", "ec", "Lincoln Memorial Arena", "Lincoln_STADIUM-ec.tdf07", 268, 47866, 35336690, 508875, 339004,
                "0e9f998c110a8bc2a1db44385df2c412710f50c7f89864c6922eeddb6288c79d", "2b3c449e948cf2c36a110df7fbc1c4b1b0d05c9fd89dac3f868816caa5673545", "e01d03edcf92511a329a436878ed5e980a46e7d28184668b619935a2fbb575bf", "583cf0b53ec09f6d1988d0488c2153ff7c1310eac4828a491327f9f8a2d62283"),
            new UntamedKnown("Dyson_STADIUM", "dyson", "mm", "Specter Arena", "Dyson_STADIUM-mm.tdf07", 285, 47650, 33413582, 556279, 178164,
                "794d9fec855ea7c35483471de5670d9fc80c4235c5ff250424fa2e95984dc91b", "0f455aa6481735adf39269e58868ca32b94cf2462a12d7b82b388ad48901e2a9", "375ca5ac230a3ad7f82eddbf36547d5f0689eee5aecfa16526692b7483c6f221", "17999ef85c3aa6d4369270c786287078ef8389aa765387ac26c8d05ca786e9a0"),
            new UntamedKnown("Edgewater_STADIUM", "edgewater", "mm", "Edgewater Arena", "Edgewater_STADIUM-mm.tdf07", 286, 47974, 35343697, 647088, 329600,
                "ff74f53064d03ff55660b214d7bb8c68c57512d34e94116290f2567714974b1e", "34f18ee7df394e8bb335d4330bbbe5c4143e63a9e94376100871250d23149800", "2b15ff707881701c97737978c0bac9e1d03df9fd4034a4823e8b27d23f3799b4", "8a3a767025e231c02a73238c1c84b33eda3dc3a6eb2938eb083848c1c1880a83"),
            // the four freestyle arenas (free ride; the tdf07 holds Untamed's AI freestyle lines, which the terrain stage reads)
            new UntamedKnown("RBWCenter_STADIUM", "rbwcenter", "fmx", "RBW Center Arena", "RBWCenter_STADIUM-fmx.tdf07", 288, 42399, 34528472, 302590, 159300,
                "47d7e0c871ba5f21e0e396cf55b555cf7a95fe93d752d7e42835e1755a88c588", "c91a5fe350a5e2a66748dea7b87d239b4e46386bb14d2d4ca8a9878b9edfd30f", "28c0c06833e2a154e57b8ad89736d019adbddbcfd0eac66d3a2504f5bd905ca1", "bcb0e7335664c44dfb067dd066ad30176f8f8c950c84042af7a6cc16d1b94af7"),
            new UntamedKnown("Southbend_STADIUM", "southbend", "fmx", "Southbend Arena", "Southbend_STADIUM-fmx.tdf07", 285, 41834, 30615376, 301142, 199092,
                "3ae2dc1ade4243a46a6cd2e565c59e6835925b9dd6a6e8554935f41b9c7d662a", "214a9417baf35ee9ab605388dd59d96cedef890831fb7000d9ccdda7fe38f821", "d49f9df4b74e695704c9502c313c6989e82a492ded6516a9afc6346d457c73fa", "0f3801efaf6835c150ebde50efa4a6ea4805a8aa30776a0729a683e48456af80"),
            new UntamedKnown("THQSpectrum_STADIUM", "thqspectrum", "fmx", "THQ Spectrum Arena", "THQSpectrum_STADIUM-fmx.tdf07", 289, 41493, 29221779, 289214, 236340,
                "62327858e79a2e235f7f0c58cd89e59ff3caa8faa0f652ad01597ce2b9f53148", "fabf1e67732c45db9de54c47a5323eb8de0048ab6e1ad734bc1b1007aa299492", "65cc529feeb4a25cec0d7eff8a56d824ba23c6bb0bb8c4530fa33f41e8321370", "efe651bcd01938b99ab96a9f3cd0f276fdea7afbd3f69271ab792ac421aec29a"),
            new UntamedKnown("WestLake_STADIUM", "westlake", "fmx", "West Lake Arena", "WestLake_STADIUM-fmx.tdf07", 288, 41568, 32559128, 252476, 138124,
                "d8b03eaab53ca811913110ee56160fa9696f0b29c82c481afbff18999a8f6030", "fcdf0ab6c901fc6275e0893efde264b7dd024dfb96092a1e6ea40d68965e789a", "5c969b190649c51377d06c9613b309e1f80eb252d4154f91887fb8315f0ec9ec", "d91d02f90ec388e7cd251c3f3e5382455e17f41800d263d889da726e695f2183"),
            // the 12 outdoor nationals (Beta_Nat_Track_Slot_1; names: MX07Tables' National locations). Crawley Creek and Split Oak have a second
            // race line (-nat1, the B Track): its own row, with the A row's level files and its own short name.
            new UntamedKnown("Sutherlin_Valley_WORLD", "sutherlin", "nat", "Sutherlin Valley", "Sutherlin_Valley_WORLD-nat.tdf07", 429, 122606, 58959486, 15542181, 670492,
                "c7acbc1d727c5e08c6d5ddb519fc2dddcaa6829bb07c71c4fe460fd55c2ba961", "7a50c919fd93c1c710009215f2e824df688a76b661d25425629fe7846877c4ce", "7ce53996f0328ebd6a25d2e33d232ff336774434977bbeac4491e1d7d0d948f4", "6f2b6cd50e6cf59ba1edf7f96fb5f59dfdec60ddec43c64c2a7ae8376eec6c49"),
            new UntamedKnown("Clearwater_WORLD", "clearwater", "nat", "Clearwater", "Clearwater_WORLD-nat.tdf07", 395, 120109, 56968191, 5249166, 921312,
                "f970cab9512dfba8827939e0cd3efb59f1ae7dddcd1a177db2643630309d3f5b", "234c4afeee6f266cac8956bbd0fc4cd153b67767b4f5a48f36b82e4dbf9df9df", "8c37acc07fafcca5d58e8fbb28e55ed0ce0891f1c779f5a4917c42d62d3eb889", "8fe9bd7ff46ba2fe56277d106496f09cdfc78b55bcea573136a4ecd7ce9a4d24"),
            new UntamedKnown("CoyoteRidge_WORLD", "coyoteridge", "nat", "Copper Valley", "CoyoteRidge_WORLD-nat.tdf07", 394, 80320, 45487671, 6938673, 670544,
                "660b00ee6be1e6664d18ffaffdfb5d6da286356ac752f212dcdcb871f8f72d99", "2c52f5c228becfe4d1633c8053a14ec2b9f10a45bb93077816e8ae63e41d6e68", "d3d594d56bb94ee5eb35b903b15760a3694fe008b937774fac3d4c16650c29e9", "f68a00dbfd286adaa469e29ed3450627608070160936399b456fdec3d3234967"),
            new UntamedKnown("Crawley_Creek_WORLD", "crawley", "nat", "Crawley Creek", "Crawley_Creek_WORLD-nat.tdf07", 391, 107534, 58493881, 7008729, 463580,
                "5d8a5c1c617f86e30003c9eccd545f6353b8b60af87a29833814621c55d590a7", "0ed9ab131ec24b66110ba5fdfac389dd498b7001f7b9a873cf88464b76c56bbd", "877a12219e0328ec96434a26cac1398b7ed03b7f5cb52eeb2bcbfe34b15120c6", "37980c95806de468a540bb299dd095f94e32906e5db023082d8bda5a819e1637"),
            new UntamedKnown("Crawley_Creek_WORLD", "crawleyb", "nat", "Crawley Creek B", "Crawley_Creek_WORLD-nat1.tdf07", 391, 107534, 58493881, 7008729, 724828,
                "5d8a5c1c617f86e30003c9eccd545f6353b8b60af87a29833814621c55d590a7", "0ed9ab131ec24b66110ba5fdfac389dd498b7001f7b9a873cf88464b76c56bbd", "2842a62abfe725cc38eafe4d2b9001dc02d7963ac56b2981accbb88bb5815f2a", "37980c95806de468a540bb299dd095f94e32906e5db023082d8bda5a819e1637"),
            new UntamedKnown("DelSol_World", "delsol", "nat", "Del Sol", "DelSol_World-nat.tdf07", 399, 125556, 54595170, 4757647, 774580,
                "cf3f351b9723e3d19367b4ab13c58b2d5511b868752f0c4724e307f57e1241a0", "530b07da21441f2cfa488ee7c0bf8e7434c82731eb9e2a4f56b7b41ef6aae954", "c36665ccdd8d7e9ed83eef84c207da689f9024183bdee8c9451fc370a85bc975", "7e7073f7002855c1f261a86d565c19477b24e9d9dd8e0da8edd4643f333d791d"),
            new UntamedKnown("Greenfield_WORLD", "greenfield", "nat", "Greenfield", "Greenfield_WORLD-nat.tdf07", 370, 104797, 57987917, 5547124, 643844,
                "ebdcdf5617bc76af18b2561163cb699f85a71328a1d7985977e5bcfaec8891ce", "90e9504ce4fbc263b45687e8a1746013d6556ea71b775232a5fd73e6179a1617", "ef696341a309aecb7e541ceb41352e133dccff874b4954586c60272fd839f94f", "bc02cf0b0fbd7d08f96bb9d05ba81a32759ff1e34f7fc82b55a32bd8a3942fe2"),
            new UntamedKnown("Kittery_Point_WORLD", "kittery", "nat", "Kittery Point", "Kittery_Point_WORLD-nat.tdf07", 402, 133542, 61196397, 6245666, 667344,
                "416e3fe700a6f175bbc79d91ef66600ce374e2f7011d9ebf9b878c9c1ac11650", "ba65be97ef821390726b412d3f387307617c78e0ed164f915d1152c16c7cc624", "dae62973329040827bac132093c98bbd7025e365e7dc568ebea55769abda7a24", "7cf5b33f375b315cf7ea1a1198b9144e2b03694160d50a1f4caa6f25355a13e4"),
            new UntamedKnown("Lakewood_WORLD", "lakewood", "nat", "Lakewood", "Lakewood_WORLD-nat.tdf07", 372, 100444, 61119435, 6227323, 863584,
                "e516a29438aeca1edec2fe0b3ce4ff2160eae624e2f4a2b5ab07f359aecbfe4d", "06830678e7ee974ddcd83a17e76314fa76e052eb124b4b568edb6eb5b44daed5", "0c5b5717357583d14ea7c29e72bd61e6259478f9831f6f57a6575b5280d1cde5", "371e60f159c95961f49a58b11caafcfcb1f0bf2fa0bed2e753295d23772e6c58"),
            new UntamedKnown("PineLakes_WORLD", "pinelakes", "nat", "Pine Lakes", "PineLakes_WORLD-nat.tdf07", 378, 88853, 60538411, 7124587, 1077612,
                "d3d66f9c5a78caf4b00b46fd714f7ad08bccec119c4fe2e01dc0871802ffa8df", "b319342c2238f59436c1f26f11efca6e25a751eb76c42c671dd961d24b4c590e", "eb6e40b280edb4cd3ce3100298a3af48c09186dc03ebf8c9c48d7ba2e3277f29", "4ae83ce272ffeba7e5ce1e5131719f6a4f6a4c83281508ce71f5a991a8160b9e"),
            new UntamedKnown("Split_Oak_WORLD", "splitoak", "nat", "Split Oak", "Split_Oak_WORLD-nat.tdf07", 400, 94652, 50875665, 10081194, 393304,
                "28b3f3f82b2406aefcc564bc3a206528cbdf1a6f7a6b618096a5def88a9702e0", "f23cbd9eff9a47e92a47e78e1a0ec1886b95b58c4cadeacb554564e170a6a641", "d03b8f0cfc50fe2c5b555b43d680cdb433c0e83933b5e8e677ad76f044aab733", "07899d3a062e6b6b9e12769eff673c61377b3de17ecda90e748c23717b072331"),
            new UntamedKnown("Split_Oak_WORLD", "splitoakb", "nat", "Split Oak B", "Split_Oak_WORLD-nat1.tdf07", 400, 94652, 50875665, 10081194, 516848,
                "28b3f3f82b2406aefcc564bc3a206528cbdf1a6f7a6b618096a5def88a9702e0", "f23cbd9eff9a47e92a47e78e1a0ec1886b95b58c4cadeacb554564e170a6a641", "e340bbb6af7022e52b0a4f2f91f6756901f51835e880aa275e29b8e2d6cd7a71", "07899d3a062e6b6b9e12769eff673c61377b3de17ecda90e748c23717b072331"),
            // the 4 outdoor freestyle worlds (free ride, Beta_Fmx_Track_Slot_1, on their national's world: its level files, their own -fmx.tdf07
            // freestyle lines and short name; names: the national location + Freestyle)
            new UntamedKnown("Sutherlin_Valley_WORLD", "sutherlin-fmx", "fmx", "Sutherlin Valley Freestyle", "Sutherlin_Valley_WORLD-fmx.tdf07", 429, 122606, 58959486, 15542181, 398036,
                "c7acbc1d727c5e08c6d5ddb519fc2dddcaa6829bb07c71c4fe460fd55c2ba961", "7a50c919fd93c1c710009215f2e824df688a76b661d25425629fe7846877c4ce", "60a755b09ed2cfdca6718647f07cf3b0976b843ccbfb717d197275f431dfddb3", "6f2b6cd50e6cf59ba1edf7f96fb5f59dfdec60ddec43c64c2a7ae8376eec6c49"),
            new UntamedKnown("Clearwater_WORLD", "clearwater-fmx", "fmx", "Clearwater Freestyle", "Clearwater_WORLD-fmx.tdf07", 395, 120109, 56968191, 5249166, 374024,
                "f970cab9512dfba8827939e0cd3efb59f1ae7dddcd1a177db2643630309d3f5b", "234c4afeee6f266cac8956bbd0fc4cd153b67767b4f5a48f36b82e4dbf9df9df", "3542ecec176ec36f84f164caf56004889ce34b015ce048c4fc4e6f823b252ffa", "8fe9bd7ff46ba2fe56277d106496f09cdfc78b55bcea573136a4ecd7ce9a4d24"),
            new UntamedKnown("DelSol_World", "delsol-fmx", "fmx", "Del Sol Freestyle", "DelSol_World-fmx.tdf07", 399, 125556, 54595170, 4757647, 257420,
                "cf3f351b9723e3d19367b4ab13c58b2d5511b868752f0c4724e307f57e1241a0", "530b07da21441f2cfa488ee7c0bf8e7434c82731eb9e2a4f56b7b41ef6aae954", "b0bf1334337a0dfc9bf80edb8db05aaba34ddf8523b3f9e6104b6aa5412c1796", "7e7073f7002855c1f261a86d565c19477b24e9d9dd8e0da8edd4643f333d791d"),
            new UntamedKnown("CoyoteRidge_WORLD", "coyoteridge-fmx", "fmx", "Copper Valley Freestyle", "CoyoteRidge_WORLD-fmx.tdf07", 394, 80320, 45487671, 6938673, 320236,
                "660b00ee6be1e6664d18ffaffdfb5d6da286356ac752f212dcdcb871f8f72d99", "2c52f5c228becfe4d1633c8053a14ec2b9f10a45bb93077816e8ae63e41d6e68", "04edc6aa6ad7710da7e88b780a55a8ce5ad4d32157861ff5be4e699aea08ce0f", "f68a00dbfd286adaa469e29ed3450627608070160936399b456fdec3d3234967"),
            // the loading compound (UI_Indoor, the hall Untamed is ridden in while an event loads): free ride only, no race line
            new UntamedKnown("UI_Indoor", "compound", "ui", "Loading Compound", null, 213, 12302, 8864892, 21454, 0,
                "ee4671350fa75941e19924e3b878d7a2c01322aa581471686f619bf9d88e5b61", "edb44bd2f457d289d0c66d684279892c7990104fa53f0fae33165bda95fdc149", null, "83b99b79f2ab7a501573611d72e87f260f487143b72b3b6e3d03ded75ec7c8de"),
            // the 10 free ride maps (mode fr: the whole *_WORLD as one free-ride track, Beta_Fmx_Track_Slot_1; UxCommon.FrWorldLevels). They also
            // read the world's other race lines (also: UxFrLines.Events, UxWater.CoursePoints). Del Sol's is the converter's delsol-fr-ruts row
            new UntamedKnown("DelSol_World", "delsol-fr", "fr", "Del Sol Free Ride", "DelSol_World-fr.tdf07", 399, 125556, 54595170, 4757647, 745096,
                "cf3f351b9723e3d19367b4ab13c58b2d5511b868752f0c4724e307f57e1241a0", "530b07da21441f2cfa488ee7c0bf8e7434c82731eb9e2a4f56b7b41ef6aae954", "445af95c93351d3e5fbd4af2e49e928d7f6a1879f7f7dfbf2e36d2e15601a707", "7e7073f7002855c1f261a86d565c19477b24e9d9dd8e0da8edd4643f333d791d", build: "delsol-fr-ruts", also: new[] {
                    ("DelSol_World-nat.tdf07", 774580L, "c36665ccdd8d7e9ed83eef84c207da689f9024183bdee8c9451fc370a85bc975"),
                    ("DelSol_World-sm.tdf07", 352020L, "8582e510e39731d6ffe4f04972a2e1798315679e9550c1ccd0d6bbba051eec30"),
                    ("DelSol_World-wp.tdf07", 471204L, "7d4297be9a7c9246b9eba9c2daf21be98c2e3739b7e5e3d30b19d581c9837bb7"),
                }),
            new UntamedKnown("Sutherlin_Valley_WORLD", "sutherlin-fr", "fr", "Sutherlin Valley Free Ride", "Sutherlin_Valley_WORLD-fr.tdf07", 429, 122606, 58959486, 15542181, 867128,
                "c7acbc1d727c5e08c6d5ddb519fc2dddcaa6829bb07c71c4fe460fd55c2ba961", "7a50c919fd93c1c710009215f2e824df688a76b661d25425629fe7846877c4ce", "01a2f6081e5c0e9cabb50c19dd7750757ead7a50898c1a6339c127e1be9b8abb", "6f2b6cd50e6cf59ba1edf7f96fb5f59dfdec60ddec43c64c2a7ae8376eec6c49", also: new[] {
                    ("Sutherlin_Valley_WORLD-nat.tdf07", 670492L, "7ce53996f0328ebd6a25d2e33d232ff336774434977bbeac4491e1d7d0d948f4"),
                    ("Sutherlin_Valley_WORLD-opx.tdf07", 880564L, "65e998a4e9edee75fd5bbcd9798d2f41a1a47d9b100aef614b885ccda03157af"),
                    ("Sutherlin_Valley_WORLD-wp.tdf07", 647464L, "d1bbab61c2c9e49fb77851fe384748625dcc54d40d82e800abdc78c6c5fcdcb5"),
                }),
            new UntamedKnown("Clearwater_WORLD", "clearwater-fr", "fr", "Clearwater Free Ride", "Clearwater_WORLD-fr.tdf07", 395, 120109, 56968191, 5249166, 498648,
                "f970cab9512dfba8827939e0cd3efb59f1ae7dddcd1a177db2643630309d3f5b", "234c4afeee6f266cac8956bbd0fc4cd153b67767b4f5a48f36b82e4dbf9df9df", "2f6ae9e33b22ac42c2ec18bbade03d6c4053595ac579889606df176137dbea3b", "8fe9bd7ff46ba2fe56277d106496f09cdfc78b55bcea573136a4ecd7ce9a4d24", also: new[] {
                    ("Clearwater_WORLD-nat.tdf07", 921312L, "8c37acc07fafcca5d58e8fbb28e55ed0ce0891f1c779f5a4917c42d62d3eb889"),
                    ("Clearwater_WORLD-sm.tdf07", 470732L, "9dedb9cfc572a314343792737eb14cec17ccc963619bb4a5583b4d88965e577b"),
                }),
            new UntamedKnown("CoyoteRidge_WORLD", "coyoteridge-fr", "fr", "Copper Valley Free Ride", "CoyoteRidge_WORLD-fr.tdf07", 394, 80320, 45487671, 6938673, 753804,
                "660b00ee6be1e6664d18ffaffdfb5d6da286356ac752f212dcdcb871f8f72d99", "2c52f5c228becfe4d1633c8053a14ec2b9f10a45bb93077816e8ae63e41d6e68", "472b84fc275f00a723266a7989e8cab1e47a13f0ae9b9f298f6d32df06760d08", "f68a00dbfd286adaa469e29ed3450627608070160936399b456fdec3d3234967", also: new[] {
                    ("CoyoteRidge_WORLD-nat.tdf07", 670544L, "d3d594d56bb94ee5eb35b903b15760a3694fe008b937774fac3d4c16650c29e9"),
                    ("CoyoteRidge_WORLD-opx.tdf07", 427648L, "b6e3ef7ac50dc3bc7b85041fdffb41eef3cf9c0ca2de79eb16e66d2d028a7237"),
                }),
            new UntamedKnown("Crawley_Creek_WORLD", "crawley-fr", "fr", "Crawley Creek Free Ride", "Crawley_Creek_WORLD-fr.tdf07", 391, 107534, 58493881, 7008729, 845172,
                "5d8a5c1c617f86e30003c9eccd545f6353b8b60af87a29833814621c55d590a7", "0ed9ab131ec24b66110ba5fdfac389dd498b7001f7b9a873cf88464b76c56bbd", "01723a6f6b7015ef0d2e110ff8b9568292d33859b7724c47edadcae055f33de5", "37980c95806de468a540bb299dd095f94e32906e5db023082d8bda5a819e1637", also: new[] {
                    ("Crawley_Creek_WORLD-nat.tdf07", 463580L, "877a12219e0328ec96434a26cac1398b7ed03b7f5cb52eeb2bcbfe34b15120c6"),
                    ("Crawley_Creek_WORLD-nat1.tdf07", 724828L, "2842a62abfe725cc38eafe4d2b9001dc02d7963ac56b2981accbb88bb5815f2a"),
                    ("Crawley_Creek_WORLD-sm.tdf07", 465888L, "b8483503a66a181883ed2cc06cd8f0277c6ced0ba1174b9025f189bf8dbae898"),
                }),
            new UntamedKnown("Greenfield_WORLD", "greenfield-fr", "fr", "Greenfield Free Ride", "Greenfield_WORLD-fr.tdf07", 370, 104797, 57987917, 5547124, 533976,
                "ebdcdf5617bc76af18b2561163cb699f85a71328a1d7985977e5bcfaec8891ce", "90e9504ce4fbc263b45687e8a1746013d6556ea71b775232a5fd73e6179a1617", "2723915355dc453c2fc8ea0d4ed2c5b04d611550b12aaf7ce6be85a54889a984", "bc02cf0b0fbd7d08f96bb9d05ba81a32759ff1e34f7fc82b55a32bd8a3942fe2", also: new[] {
                    ("Greenfield_WORLD-nat.tdf07", 643844L, "ef696341a309aecb7e541ceb41352e133dccff874b4954586c60272fd839f94f"),
                    ("Greenfield_WORLD-sm.tdf07", 393500L, "1c73e66dd835e1d989a076a8ff03e003f1fb300205d96172152cd67bafad867b"),
                    ("Greenfield_WORLD-wp.tdf07", 514988L, "8881dc93362d66c02e4ba9afc2fc7557e1c273e7641b76feabdb1d6a49b39571"),
                }),
            new UntamedKnown("Kittery_Point_WORLD", "kittery-fr", "fr", "Kittery Point Free Ride", "Kittery_Point_WORLD-fr.tdf07", 402, 133542, 61196397, 6245666, 450176,
                "416e3fe700a6f175bbc79d91ef66600ce374e2f7011d9ebf9b878c9c1ac11650", "ba65be97ef821390726b412d3f387307617c78e0ed164f915d1152c16c7cc624", "166594d3f65e8a92102fc09858200b2e57216e2eb4ba5022c39fe8a37a9e954d", "7cf5b33f375b315cf7ea1a1198b9144e2b03694160d50a1f4caa6f25355a13e4", also: new[] {
                    ("Kittery_Point_WORLD-nat.tdf07", 667344L, "dae62973329040827bac132093c98bbd7025e365e7dc568ebea55769abda7a24"),
                    ("Kittery_Point_WORLD-opx.tdf07", 828420L, "048af2ed2e4e3d87e7130b762d850c42d01f2a01b5d51b37123ceb3975460846"),
                    ("Kittery_Point_WORLD-wp.tdf07", 486920L, "eb5f76cfdb920b0352bce5d282884872e10442a7616072c60eec52ff991056d7"),
                }),
            new UntamedKnown("Lakewood_WORLD", "lakewood-fr", "fr", "Lakewood Free Ride", "Lakewood_WORLD-fr.tdf07", 372, 100444, 61119435, 6227323, 732344,
                "e516a29438aeca1edec2fe0b3ce4ff2160eae624e2f4a2b5ab07f359aecbfe4d", "06830678e7ee974ddcd83a17e76314fa76e052eb124b4b568edb6eb5b44daed5", "9e29765c7a9b0c0f1113411330ef7cedeb166d6c2f89f76896439350082ea85c", "371e60f159c95961f49a58b11caafcfcb1f0bf2fa0bed2e753295d23772e6c58", also: new[] {
                    ("Lakewood_WORLD-nat.tdf07", 863584L, "0c5b5717357583d14ea7c29e72bd61e6259478f9831f6f57a6575b5280d1cde5"),
                    ("Lakewood_WORLD-opx.tdf07", 418780L, "82f60af89c0d0b570223c12d0b76abc063e66094144d97ea74e2261f7c38a779"),
                    ("Lakewood_WORLD-opx1.tdf07", 571124L, "7a911e15d8f2ffb48ea103ae64862eaa7c1a4821f90e69fa3d3f374d289fc890"),
                }),
            new UntamedKnown("PineLakes_WORLD", "pinelakes-fr", "fr", "Pine Lakes Free Ride", "PineLakes_WORLD-fr.tdf07", 378, 88853, 60538411, 7124587, 1235036,
                "d3d66f9c5a78caf4b00b46fd714f7ad08bccec119c4fe2e01dc0871802ffa8df", "b319342c2238f59436c1f26f11efca6e25a751eb76c42c671dd961d24b4c590e", "6c1a50a1598e5c5329d82ed2f288614761da1768427ecd45eb42662fd9dcd0ab", "4ae83ce272ffeba7e5ce1e5131719f6a4f6a4c83281508ce71f5a991a8160b9e", also: new[] {
                    ("PineLakes_WORLD-nat.tdf07", 1077612L, "eb6e40b280edb4cd3ce3100298a3af48c09186dc03ebf8c9c48d7ba2e3277f29"),
                    ("PineLakes_WORLD-sm.tdf07", 647880L, "7f6f6644e12ae4f6e3e0f0c739160fac0c8ff891f822a47d8ef8b1a2ac2b0eda"),
                    ("PineLakes_WORLD-opx.tdf07", 640548L, "04d117f4987465882e4be41af671df647623271f7f92d2023b2a34767a7011e7"),
                }),
            new UntamedKnown("Split_Oak_WORLD", "splitoak-fr", "fr", "Split Oak Free Ride", "Split_Oak_WORLD-fr.tdf07", 400, 94652, 50875665, 10081194, 739148,
                "28b3f3f82b2406aefcc564bc3a206528cbdf1a6f7a6b618096a5def88a9702e0", "f23cbd9eff9a47e92a47e78e1a0ec1886b95b58c4cadeacb554564e170a6a641", "8aa2c19d36d8484aee13df096e1837bae24b977575bb0513565e322e736a31f2", "07899d3a062e6b6b9e12769eff673c61377b3de17ecda90e748c23717b072331", also: new[] {
                    ("Split_Oak_WORLD-nat.tdf07", 393304L, "d03b8f0cfc50fe2c5b555b43d680cdb433c0e83933b5e8e677ad76f044aab733"),
                    ("Split_Oak_WORLD-nat1.tdf07", 516848L, "e340bbb6af7022e52b0a4f2f91f6756901f51835e880aa275e29b8e2d6cd7a71"),
                    ("Split_Oak_WORLD-sm.tdf07", 370788L, "2f5a684f915f188d8b9242f9d8ee9bc1fa5f8673c58bb9feaeb999bb49e50751"),
                    ("Split_Oak_WORLD-wp.tdf07", 344600L, "870f3840c74b30026ae2e40ba1e3c7577620df80380d1e4385cf0b2a385b8c4e"),
                }),
            // the 6 supermoto courses (mode sm: Untamed's -sm race line, a national slot; UxCommon.EventLevels)
            new UntamedKnown("DelSol_World", "delsol-sm", "sm", "Del Sol Supermoto", "DelSol_World-sm.tdf07", 399, 125556, 54595170, 4757647, 352020,
                "cf3f351b9723e3d19367b4ab13c58b2d5511b868752f0c4724e307f57e1241a0", "530b07da21441f2cfa488ee7c0bf8e7434c82731eb9e2a4f56b7b41ef6aae954", "8582e510e39731d6ffe4f04972a2e1798315679e9550c1ccd0d6bbba051eec30", "7e7073f7002855c1f261a86d565c19477b24e9d9dd8e0da8edd4643f333d791d"),
            new UntamedKnown("Clearwater_WORLD", "clearwater-sm", "sm", "Clearwater Supermoto", "Clearwater_WORLD-sm.tdf07", 395, 120109, 56968191, 5249166, 470732,
                "f970cab9512dfba8827939e0cd3efb59f1ae7dddcd1a177db2643630309d3f5b", "234c4afeee6f266cac8956bbd0fc4cd153b67767b4f5a48f36b82e4dbf9df9df", "9dedb9cfc572a314343792737eb14cec17ccc963619bb4a5583b4d88965e577b", "8fe9bd7ff46ba2fe56277d106496f09cdfc78b55bcea573136a4ecd7ce9a4d24"),
            new UntamedKnown("Crawley_Creek_WORLD", "crawley-sm", "sm", "Crawley Creek Supermoto", "Crawley_Creek_WORLD-sm.tdf07", 391, 107534, 58493881, 7008729, 465888,
                "5d8a5c1c617f86e30003c9eccd545f6353b8b60af87a29833814621c55d590a7", "0ed9ab131ec24b66110ba5fdfac389dd498b7001f7b9a873cf88464b76c56bbd", "b8483503a66a181883ed2cc06cd8f0277c6ced0ba1174b9025f189bf8dbae898", "37980c95806de468a540bb299dd095f94e32906e5db023082d8bda5a819e1637"),
            new UntamedKnown("Greenfield_WORLD", "greenfield-sm", "sm", "Greenfield Supermoto", "Greenfield_WORLD-sm.tdf07", 370, 104797, 57987917, 5547124, 393500,
                "ebdcdf5617bc76af18b2561163cb699f85a71328a1d7985977e5bcfaec8891ce", "90e9504ce4fbc263b45687e8a1746013d6556ea71b775232a5fd73e6179a1617", "1c73e66dd835e1d989a076a8ff03e003f1fb300205d96172152cd67bafad867b", "bc02cf0b0fbd7d08f96bb9d05ba81a32759ff1e34f7fc82b55a32bd8a3942fe2"),
            new UntamedKnown("PineLakes_WORLD", "pinelakes-sm", "sm", "Pine Lakes Supermoto", "PineLakes_WORLD-sm.tdf07", 378, 88853, 60538411, 7124587, 647880,
                "d3d66f9c5a78caf4b00b46fd714f7ad08bccec119c4fe2e01dc0871802ffa8df", "b319342c2238f59436c1f26f11efca6e25a751eb76c42c671dd961d24b4c590e", "7f6f6644e12ae4f6e3e0f0c739160fac0c8ff891f822a47d8ef8b1a2ac2b0eda", "4ae83ce272ffeba7e5ce1e5131719f6a4f6a4c83281508ce71f5a991a8160b9e"),
            new UntamedKnown("Split_Oak_WORLD", "splitoak-sm", "sm", "Split Oak Supermoto", "Split_Oak_WORLD-sm.tdf07", 400, 94652, 50875665, 10081194, 370788,
                "28b3f3f82b2406aefcc564bc3a206528cbdf1a6f7a6b618096a5def88a9702e0", "f23cbd9eff9a47e92a47e78e1a0ec1886b95b58c4cadeacb554564e170a6a641", "2f5a684f915f188d8b9242f9d8ee9bc1fa5f8673c58bb9feaeb999bb49e50751", "07899d3a062e6b6b9e12769eff673c61377b3de17ecda90e748c23717b072331"),
            // the 6 opencross courses (mode opx: Untamed's -opx / -opx1 race line, a national slot)
            new UntamedKnown("CoyoteRidge_WORLD", "coyoteridge-opx", "opx", "Copper Valley Opencross", "CoyoteRidge_WORLD-opx.tdf07", 394, 80320, 45487671, 6938673, 427648,
                "660b00ee6be1e6664d18ffaffdfb5d6da286356ac752f212dcdcb871f8f72d99", "2c52f5c228becfe4d1633c8053a14ec2b9f10a45bb93077816e8ae63e41d6e68", "b6e3ef7ac50dc3bc7b85041fdffb41eef3cf9c0ca2de79eb16e66d2d028a7237", "f68a00dbfd286adaa469e29ed3450627608070160936399b456fdec3d3234967"),
            new UntamedKnown("Sutherlin_Valley_WORLD", "sutherlin-opx", "opx", "Sutherlin Valley Opencross", "Sutherlin_Valley_WORLD-opx.tdf07", 429, 122606, 58959486, 15542181, 880564,
                "c7acbc1d727c5e08c6d5ddb519fc2dddcaa6829bb07c71c4fe460fd55c2ba961", "7a50c919fd93c1c710009215f2e824df688a76b661d25425629fe7846877c4ce", "65e998a4e9edee75fd5bbcd9798d2f41a1a47d9b100aef614b885ccda03157af", "6f2b6cd50e6cf59ba1edf7f96fb5f59dfdec60ddec43c64c2a7ae8376eec6c49"),
            new UntamedKnown("Kittery_Point_WORLD", "kittery-opx", "opx", "Kittery Point Opencross", "Kittery_Point_WORLD-opx.tdf07", 402, 133542, 61196397, 6245666, 828420,
                "416e3fe700a6f175bbc79d91ef66600ce374e2f7011d9ebf9b878c9c1ac11650", "ba65be97ef821390726b412d3f387307617c78e0ed164f915d1152c16c7cc624", "048af2ed2e4e3d87e7130b762d850c42d01f2a01b5d51b37123ceb3975460846", "7cf5b33f375b315cf7ea1a1198b9144e2b03694160d50a1f4caa6f25355a13e4"),
            new UntamedKnown("Lakewood_WORLD", "lakewood-opx", "opx", "Lakewood Opencross", "Lakewood_WORLD-opx.tdf07", 372, 100444, 61119435, 6227323, 418780,
                "e516a29438aeca1edec2fe0b3ce4ff2160eae624e2f4a2b5ab07f359aecbfe4d", "06830678e7ee974ddcd83a17e76314fa76e052eb124b4b568edb6eb5b44daed5", "82f60af89c0d0b570223c12d0b76abc063e66094144d97ea74e2261f7c38a779", "371e60f159c95961f49a58b11caafcfcb1f0bf2fa0bed2e753295d23772e6c58"),
            new UntamedKnown("Lakewood_WORLD", "lakewood-opx1", "opx", "Lakewood Opencross B", "Lakewood_WORLD-opx1.tdf07", 372, 100444, 61119435, 6227323, 571124,
                "e516a29438aeca1edec2fe0b3ce4ff2160eae624e2f4a2b5ab07f359aecbfe4d", "06830678e7ee974ddcd83a17e76314fa76e052eb124b4b568edb6eb5b44daed5", "7a911e15d8f2ffb48ea103ae64862eaa7c1a4821f90e69fa3d3f374d289fc890", "371e60f159c95961f49a58b11caafcfcb1f0bf2fa0bed2e753295d23772e6c58"),
            new UntamedKnown("PineLakes_WORLD", "pinelakes-opx", "opx", "Pine Lakes Opencross", "PineLakes_WORLD-opx.tdf07", 378, 88853, 60538411, 7124587, 640548,
                "d3d66f9c5a78caf4b00b46fd714f7ad08bccec119c4fe2e01dc0871802ffa8df", "b319342c2238f59436c1f26f11efca6e25a751eb76c42c671dd961d24b4c590e", "04d117f4987465882e4be41af671df647623271f7f92d2023b2a34767a7011e7", "4ae83ce272ffeba7e5ce1e5131719f6a4f6a4c83281508ce71f5a991a8160b9e"),
            // the waypoint races (mode wp, Reflex's WaypointRace): Untamed's five -wp race lines, then the authored point-to-point runs
            // (UxAuthored): their race line is made from the disc's template line (the row's tdf), not read from the disc
            new UntamedKnown("Kittery_Point_WORLD", "kittery-wp", "wp", "Kittery Point Waypoint Race", "Kittery_Point_WORLD-wp.tdf07", 402, 133542, 61196397, 6245666, 486920,
                "416e3fe700a6f175bbc79d91ef66600ce374e2f7011d9ebf9b878c9c1ac11650", "ba65be97ef821390726b412d3f387307617c78e0ed164f915d1152c16c7cc624", "eb5f76cfdb920b0352bce5d282884872e10442a7616072c60eec52ff991056d7", "7cf5b33f375b315cf7ea1a1198b9144e2b03694160d50a1f4caa6f25355a13e4"),
            new UntamedKnown("DelSol_World", "delsol-wp", "wp", "Del Sol Waypoint Race", "DelSol_World-wp.tdf07", 399, 125556, 54595170, 4757647, 471204,
                "cf3f351b9723e3d19367b4ab13c58b2d5511b868752f0c4724e307f57e1241a0", "530b07da21441f2cfa488ee7c0bf8e7434c82731eb9e2a4f56b7b41ef6aae954", "7d4297be9a7c9246b9eba9c2daf21be98c2e3739b7e5e3d30b19d581c9837bb7", "7e7073f7002855c1f261a86d565c19477b24e9d9dd8e0da8edd4643f333d791d"),
            new UntamedKnown("Sutherlin_Valley_WORLD", "sutherlin-wp", "wp", "Sutherlin Valley Waypoint Race", "Sutherlin_Valley_WORLD-wp.tdf07", 429, 122606, 58959486, 15542181, 647464,
                "c7acbc1d727c5e08c6d5ddb519fc2dddcaa6829bb07c71c4fe460fd55c2ba961", "7a50c919fd93c1c710009215f2e824df688a76b661d25425629fe7846877c4ce", "d1bbab61c2c9e49fb77851fe384748625dcc54d40d82e800abdc78c6c5fcdcb5", "6f2b6cd50e6cf59ba1edf7f96fb5f59dfdec60ddec43c64c2a7ae8376eec6c49"),
            new UntamedKnown("Greenfield_WORLD", "greenfield-wp", "wp", "Greenfield Waypoint Race", "Greenfield_WORLD-wp.tdf07", 370, 104797, 57987917, 5547124, 514988,
                "ebdcdf5617bc76af18b2561163cb699f85a71328a1d7985977e5bcfaec8891ce", "90e9504ce4fbc263b45687e8a1746013d6556ea71b775232a5fd73e6179a1617", "8881dc93362d66c02e4ba9afc2fc7557e1c273e7641b76feabdb1d6a49b39571", "bc02cf0b0fbd7d08f96bb9d05ba81a32759ff1e34f7fc82b55a32bd8a3942fe2"),
            new UntamedKnown("Split_Oak_WORLD", "splitoak-wp", "wp", "Split Oak Waypoint Race", "Split_Oak_WORLD-wp.tdf07", 400, 94652, 50875665, 10081194, 344600,
                "28b3f3f82b2406aefcc564bc3a206528cbdf1a6f7a6b618096a5def88a9702e0", "f23cbd9eff9a47e92a47e78e1a0ec1886b95b58c4cadeacb554564e170a6a641", "870f3840c74b30026ae2e40ba1e3c7577620df80380d1e4385cf0b2a385b8c4e", "07899d3a062e6b6b9e12769eff673c61377b3de17ecda90e748c23717b072331"),
            new UntamedKnown("PineLakes_WORLD", "pinelakes-road", "wp", "Pine Lakes Mountain Road", "PineLakes_WORLD-sm.tdf07", 378, 88853, 60538411, 7124587, 647880,
                "d3d66f9c5a78caf4b00b46fd714f7ad08bccec119c4fe2e01dc0871802ffa8df", "b319342c2238f59436c1f26f11efca6e25a751eb76c42c671dd961d24b4c590e", "7f6f6644e12ae4f6e3e0f0c739160fac0c8ff891f822a47d8ef8b1a2ac2b0eda", "4ae83ce272ffeba7e5ce1e5131719f6a4f6a4c83281508ce71f5a991a8160b9e"),
            new UntamedKnown("PineLakes_WORLD", "pinelakes-road-down", "wp", "Pine Lakes Mountain Road Downhill", "PineLakes_WORLD-sm.tdf07", 378, 88853, 60538411, 7124587, 647880,
                "d3d66f9c5a78caf4b00b46fd714f7ad08bccec119c4fe2e01dc0871802ffa8df", "b319342c2238f59436c1f26f11efca6e25a751eb76c42c671dd961d24b4c590e", "7f6f6644e12ae4f6e3e0f0c739160fac0c8ff891f822a47d8ef8b1a2ac2b0eda", "4ae83ce272ffeba7e5ce1e5131719f6a4f6a4c83281508ce71f5a991a8160b9e"),
            new UntamedKnown("PineLakes_WORLD", "pinelakes-lake", "wp", "Pine Lakes Lake Road (left)", "PineLakes_WORLD-sm.tdf07", 378, 88853, 60538411, 7124587, 647880,
                "d3d66f9c5a78caf4b00b46fd714f7ad08bccec119c4fe2e01dc0871802ffa8df", "b319342c2238f59436c1f26f11efca6e25a751eb76c42c671dd961d24b4c590e", "7f6f6644e12ae4f6e3e0f0c739160fac0c8ff891f822a47d8ef8b1a2ac2b0eda", "4ae83ce272ffeba7e5ce1e5131719f6a4f6a4c83281508ce71f5a991a8160b9e"),
            new UntamedKnown("PineLakes_WORLD", "pinelakes-lake-right", "wp", "Pine Lakes Lake Road (right)", "PineLakes_WORLD-sm.tdf07", 378, 88853, 60538411, 7124587, 647880,
                "d3d66f9c5a78caf4b00b46fd714f7ad08bccec119c4fe2e01dc0871802ffa8df", "b319342c2238f59436c1f26f11efca6e25a751eb76c42c671dd961d24b4c590e", "7f6f6644e12ae4f6e3e0f0c739160fac0c8ff891f822a47d8ef8b1a2ac2b0eda", "4ae83ce272ffeba7e5ce1e5131719f6a4f6a4c83281508ce71f5a991a8160b9e"),
            new UntamedKnown("Split_Oak_WORLD", "splitoak-road-right", "wp", "Split Oak Outer Road (right)", "Split_Oak_WORLD-sm.tdf07", 400, 94652, 50875665, 10081194, 370788,
                "28b3f3f82b2406aefcc564bc3a206528cbdf1a6f7a6b618096a5def88a9702e0", "f23cbd9eff9a47e92a47e78e1a0ec1886b95b58c4cadeacb554564e170a6a641", "2f5a684f915f188d8b9242f9d8ee9bc1fa5f8673c58bb9feaeb999bb49e50751", "07899d3a062e6b6b9e12769eff673c61377b3de17ecda90e748c23717b072331"),
            new UntamedKnown("Split_Oak_WORLD", "splitoak-road-left", "wp", "Split Oak Outer Road (left)", "Split_Oak_WORLD-sm.tdf07", 400, 94652, 50875665, 10081194, 370788,
                "28b3f3f82b2406aefcc564bc3a206528cbdf1a6f7a6b618096a5def88a9702e0", "f23cbd9eff9a47e92a47e78e1a0ec1886b95b58c4cadeacb554564e170a6a641", "2f5a684f915f188d8b9242f9d8ee9bc1fa5f8673c58bb9feaeb999bb49e50751", "07899d3a062e6b6b9e12769eff673c61377b3de17ecda90e748c23717b072331"),
            new UntamedKnown("Greenfield_WORLD", "greenfield-trail-wp", "wp", "Greenfield Trail Run", "Greenfield_WORLD-sm.tdf07", 370, 104797, 57987917, 5547124, 393500,
                "ebdcdf5617bc76af18b2561163cb699f85a71328a1d7985977e5bcfaec8891ce", "90e9504ce4fbc263b45687e8a1746013d6556ea71b775232a5fd73e6179a1617", "1c73e66dd835e1d989a076a8ff03e003f1fb300205d96172152cd67bafad867b", "bc02cf0b0fbd7d08f96bb9d05ba81a32759ff1e34f7fc82b55a32bd8a3942fe2"),
            // the authored laps (UxAuthored, from their template line): the oval and the speedway (mode oval, raced as a National) and
            // the loading compound's race (mode race, raced as a Supercross; the template is Fairview's EnduroCross line)
            new UntamedKnown("Clearwater_WORLD", "clearwater-oval", "oval", "Clearwater Oval", "Clearwater_WORLD-sm.tdf07", 395, 120109, 56968191, 5249166, 470732,
                "f970cab9512dfba8827939e0cd3efb59f1ae7dddcd1a177db2643630309d3f5b", "234c4afeee6f266cac8956bbd0fc4cd153b67767b4f5a48f36b82e4dbf9df9df", "9dedb9cfc572a314343792737eb14cec17ccc963619bb4a5583b4d88965e577b", "8fe9bd7ff46ba2fe56277d106496f09cdfc78b55bcea573136a4ecd7ce9a4d24"),
            new UntamedKnown("Crawley_Creek_WORLD", "crawley-oval", "oval", "Crawley Creek Speedway", "Crawley_Creek_WORLD-sm.tdf07", 391, 107534, 58493881, 7008729, 465888,
                "5d8a5c1c617f86e30003c9eccd545f6353b8b60af87a29833814621c55d590a7", "0ed9ab131ec24b66110ba5fdfac389dd498b7001f7b9a873cf88464b76c56bbd", "b8483503a66a181883ed2cc06cd8f0277c6ced0ba1174b9025f189bf8dbae898", "37980c95806de468a540bb299dd095f94e32906e5db023082d8bda5a819e1637"),
            new UntamedKnown("UI_Indoor", "compound-race", "race", "Loading Compound Race", "Fairview_STADIUM-ec.tdf07", 213, 12302, 8864892, 21454, 356848,
                "ee4671350fa75941e19924e3b878d7a2c01322aa581471686f619bf9d88e5b61", "edb44bd2f457d289d0c66d684279892c7990104fa53f0fae33165bda95fdc149", "5def8c031d4f5eeb407fd5cd24689d1705d7cffe18264740826d070fa68c3b46", "83b99b79f2ab7a501573611d72e87f260f487143b72b3b6e3d03ded75ec7c8de"),
        };

        /// The number of tracks the table supports (each short name once, whatever its disc revisions; the two race lines of a national are two).
        public static int TrackCount => KnownTracks.Select(k => k.shortName).Distinct(StringComparer.Ordinal).Count();

        /// A track of the table, by its short name (its identity: the A and B lines of a national share their level).
        public static bool IsKnown(string shortName) => KnownTracks.Any(k => k.shortName == shortName);
        /// The table's rows of a disc level (every track and disc revision of it).
        static IEnumerable<UntamedKnown> RowsOfLevel(string level) => KnownTracks.Where(k => string.Equals(k.level, level, StringComparison.OrdinalIgnoreCase));
        static bool SameTrack(UntamedTrackSource t, string shortName) => t.known.shortName == shortName;
        /// A track's place in the table (the order of its short name's first row).
        static int Order(UntamedKnown k) => Array.FindIndex(KnownTracks, x => x.shortName == k.shortName);

        /// The names a disc folder is read for: the level files, the race lines and default.xex (the title id).
        static bool DiscFile(string name) => name.IndexOf(".xenon.", StringComparison.OrdinalIgnoreCase) >= 0
                                             || name.EndsWith(".tdf07", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "default.xex", StringComparison.OrdinalIgnoreCase);

        /// Opens the sources (each a disc image or a folder) and checks every track found. tracksFolder: Mods/Tracks (read on the main thread:
        /// TrackMods.Folder), for the tracks converted before; null skips that. progress: (what is being read, fraction done).
        public static UntamedSources Scan(IEnumerable<string> paths, string tracksFolder, Action<string, float> progress, CancellationToken cancel)
        {
            var r = new UntamedSources();
            // a scan that does not end (cancelled, an error) closes what it opened: nobody else gets its volumes to dispose
            try { Scan(r, paths, tracksFolder, progress, cancel); return r; }
            catch { r.Dispose(); throw; }
        }

        /// The trophy trucks and buggies of the scan's disc (UntamedVehicles.List: MX07Tables.bxml beside the folder of the level files that
        /// hold a stadium; a supported track's disc first): found.vehicles and found.vehicleDisc, or found.vehiclesProblem. Only reads.
        public static void FindVehicles(UntamedSources found, CancellationToken cancel = default)
        {
            if (found == null) return;
            found.vehicles.Clear(); found.vehicleDisc = null; found.vehiclesProblem = null;
            foreach (var (volume, directory, root) in found.tracks.Where(t => t.volume != null && t.directory != null).OrderBy(t => t.Ok ? 0 : 1)
                                                          .Select(t => (t.volume, t.directory, t.root)).Distinct().ToList())
            {
                cancel.ThrowIfCancellationRequested();
                var disc = new UxDisc(volume, directory, root);   // (not disposed: the volume is the scan's)
                try
                {
                    found.vehicles.AddRange(UntamedVehicles.List(disc, cancel));
                    found.vehicleDisc = disc; found.vehiclesProblem = null;
                    return;
                }
                catch (Exception e) when (e is UxException || e is AliveImportException || e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
                {
                    if (found.vehiclesProblem == null) found.vehiclesProblem = "The vehicles of " + volume.displayName + " can't be read: " + e.Message;
                }
            }
        }

        static void Scan(UntamedSources r, IEnumerable<string> paths, string tracksFolder, Action<string, float> progress, CancellationToken cancel)
        {
            foreach (var path in paths)
            {
                cancel.ThrowIfCancellationRequested();
                try { Open(path, r, progress); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { r.warnings.Add(ReflexPaths.LabelOf(path) + ": " + ex.Message); }
            }
            // every level file set: <dir>/<level>.xenon.level, the race line in <dir>/../AI (the disc's layout)
            var found = new List<(Volume v, string dir, string level)>();
            foreach (var v in r.volumes)
                foreach (var f in v.files.Where(f => f.Name.EndsWith(".xenon.level", StringComparison.OrdinalIgnoreCase)))
                    found.Add((v, f.Directory, f.Name.Substring(0, f.Name.Length - ".xenon.level".Length)));
            var titles = new Dictionary<(Volume, string), uint?>();
            int total = found.Select(x => x.level).Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(RowsOfLevel).Select(k => k.shortName).Distinct(StringComparer.Ordinal).Count();
            foreach (var (v, dir, level) in found)
            {
                cancel.ThrowIfCancellationRequested();
                // a level's rows: its tracks (a national with two race lines has two), each with one row per supported disc revision
                var rows = RowsOfLevel(level).ToList();
                if (rows.Count == 0)
                {
                    if ((level.EndsWith("_STADIUM", StringComparison.OrdinalIgnoreCase) || level.EndsWith("_WORLD", StringComparison.OrdinalIgnoreCase))
                        && !r.unsupported.Contains(level, StringComparer.OrdinalIgnoreCase)) r.unsupported.Add(level);
                    continue;
                }
                // the tracks of this level not found ready in an earlier source
                var shorts = rows.Select(k => k.shortName).Distinct(StringComparer.Ordinal).Where(sn => !r.tracks.Any(t => SameTrack(t, sn) && t.Ok)).ToList();
                if (shorts.Count == 0) continue;
                string root = dir.Length == 0 ? null : dir.LastIndexOf('/') < 0 ? "" : dir.Substring(0, dir.LastIndexOf('/'));
                // another game's disc (Alive also has a Database folder of .xenon files): its default.xex says so
                if (root != null)
                {
                    if (!titles.TryGetValue((v, root), out uint? title))
                    {
                        try { title = XexTitle(v, root, cancel); }
                        catch (AliveImportException) { title = null; }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { title = null; r.warnings.Add(Where(v, root) + "/default.xex can't be read: " + ex.Message); }
                        titles[(v, root)] = title;
                        if (title != null && title != TitleId) r.warnings.Add(Where(v, root) + ": not MX vs ATV Untamed (title " + title.Value.ToString("X8") + ")");
                    }
                    if (title != null && title != TitleId) continue;
                }
                foreach (string shortName in shorts)
                {
                    cancel.ThrowIfCancellationRequested();
                    var revisions = rows.Where(k => k.shortName == shortName).ToList();
                    progress?.Invoke("Checking " + revisions[0].name, total == 0 ? 0 : (float)r.tracks.Count / total);
                    // the first row the files match, else the first row's difference
                    UntamedTrackSource src = null;
                    foreach (var known in revisions)
                    {
                        var s = new UntamedTrackSource { known = known, volume = v, directory = dir, root = root };
                        s.problem = Check(s, cancel);
                        if (src == null || s.problem == null) src = s;
                        if (s.problem == null) break;
                    }
                    src.bytes = Files(src).Where(x => x != null).Sum(x => x.size) + src.known.also.Select(a => AlsoFile(src, a.file)).Where(x => x != null).Sum(x => x.size);
                    r.tracks.RemoveAll(t => SameTrack(t, shortName));
                    r.tracks.Add(src);
                }
            }
            foreach (var t in r.tracks)
            {
                t.installed = InstalledFolder(tracksFolder, t.known);
                t.imported = ImportedFolder(tracksFolder, t.known);
                t.handInstalled = HandInstalled(tracksFolder, t.known);
                t.inTheWay = DestinationProblem(tracksFolder, t.known);
            }
            r.tracks.Sort((a, b) => Order(a.known).CompareTo(Order(b.known)));
            r.unsupported.Sort(StringComparer.OrdinalIgnoreCase);
            progress?.Invoke("Done", 1);
        }

        /// A level of UntamedSources.unsupported as the player knows the track: without its _STADIUM / _WORLD suffix, its words spaced
        /// ("DelSol_World" -> "Del Sol", "Sutherlin_Valley_WORLD" -> "Sutherlin Valley").
        public static string UnsupportedName(string level)
        {
            if (string.IsNullOrEmpty(level)) return level;
            foreach (string suffix in new[] { "_STADIUM", "_WORLD" })
                if (level.Length > suffix.Length && level.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { level = level.Substring(0, level.Length - suffix.Length); break; }
            var sb = new StringBuilder();
            for (int i = 0; i < level.Length; i++)
            {
                char ch = level[i];
                if (ch == '_') { if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' '); continue; }
                if (char.IsUpper(ch) && i > 0 && char.IsLower(level[i - 1])) sb.Append(' ');
                sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        static void Open(string path, UntamedSources r, Action<string, float> progress)
        {
            path = Path.GetFullPath(path);
            if (r.volumes.Any(v => ReflexPaths.SamePath(v.origin, path))) return;
            if (File.Exists(path))
            {
                progress?.Invoke("Reading " + Path.GetFileName(path), 0);
                var disc = new DiscVolume(path) { displayName = Path.GetFileName(path) };
                uint? title = null;
                try { title = XexTitle(disc, "", CancellationToken.None); }
                catch (AliveImportException) { }
                catch (Exception) { disc.Dispose(); throw; }
                if (title != null && title != TitleId)
                {
                    disc.Dispose();
                    r.warnings.Add(disc.displayName + ": not MX vs ATV Untamed (title " + title.Value.ToString("X8") + ")");
                    return;
                }
                r.volumes.Add(disc);
                r.sources.Add(disc.displayName + "  ·  disc image, " + disc.layout + (title != null ? "  ·  title " + title.Value.ToString("X8") : "  ·  no default.xex"));
                return;
            }
            Bin.Require(Directory.Exists(path), "Not found: " + path);
            progress?.Invoke("Reading " + ReflexPaths.LabelOf(path), 0);
            var folder = new FolderVolume(path, 3, DiscFile) { displayName = ReflexPaths.LabelOf(path) };
            if (!folder.files.Any(f => f.Name.EndsWith(".xenon.level", StringComparison.OrdinalIgnoreCase)))
            {
                folder.Dispose();
                r.warnings.Add(ReflexPaths.LabelOf(path) + ": no MX vs ATV Untamed levels found (choose the disc image, or the folder that holds Database and AI)");
                return;
            }
            r.volumes.Add(folder);
            r.sources.Add(folder.displayName + "  ·  extracted disc folder");
        }

        static string Where(Volume v, string root) => root.Length == 0 ? v.displayName : v.displayName + "/" + root;

        /// The title id of <root>/default.xex (the XEX2 execution info, optional header 0x00040006); null when the file is not there.
        public static uint? XexTitle(Volume v, string root, CancellationToken cancel)
        {
            var f = v.Find(root.Length == 0 ? "default.xex" : root + "/default.xex");
            if (f == null) return null;
            int n = (int)Math.Min(f.size, 0x10000);
            var x = v.ReadRange(f, 0, n, cancel);
            Bin.Require(n >= 0x18 && Bin.StartsWith(x, "XEX2"), "default.xex is not an Xbox 360 executable");
            uint count = Bin.U32BE(x, 0x14);
            for (int i = 0; i < Math.Min(count, 64u) && 0x18 + i * 8 + 8 <= n; i++)
            {
                uint key = Bin.U32BE(x, 0x18 + i * 8), value = Bin.U32BE(x, 0x1C + i * 8);
                if (key == 0x00040006 && (long)value + 16 <= n) return Bin.U32BE(x, (int)value + 12);
            }
            return null;
        }

        static string FilePath(UntamedTrackSource s, string suffix) => (s.directory.Length == 0 ? "" : s.directory + "/") + s.known.level + ".xenon." + suffix;
        static string TdfPath(UntamedTrackSource s) => s.root == null || !s.known.HasRaceLine ? null : (s.root.Length == 0 ? "" : s.root + "/") + "AI/" + s.known.TdfName;
        /// Another race line of the disc's AI folder (UntamedKnown.also; null: missing, or no AI folder).
        static VolumeFile AlsoFile(UntamedTrackSource s, string file) => s.root == null ? null : s.volume.Find((s.root.Length == 0 ? "" : s.root + "/") + "AI/" + file);

        /// The level's four files, then its race line (null: missing).
        static VolumeFile[] Files(UntamedTrackSource s)
        {
            var r = Suffixes.Select(x => s.volume.Find(FilePath(s, x))).ToList();
            string tdf = TdfPath(s);
            r.Add(tdf == null ? null : s.volume.Find(tdf));
            return r.ToArray();
        }

        /// null: the supported disc's files; else what differs.
        static string Check(UntamedTrackSource s, CancellationToken cancel)
        {
            var k = s.known; var files = Files(s);
            for (int i = 0; i < 4; i++)
            {
                if (files[i] == null) return "missing Database/" + k.level + ".xenon." + Suffixes[i];
                if (files[i].size != k.sizes[i]) return k.level + ".xenon." + Suffixes[i] + " differs from the supported disc (size)";
            }
            if (k.HasRaceLine && files[4] == null) return "missing AI/" + k.TdfName + (s.root == null ? " (choose the folder that holds both Database and AI)" : "");
            if (k.HasRaceLine && files[4].size != k.sizes[4]) return k.TdfName + " differs from the supported disc (size)";
            var also = k.also.Select(a => AlsoFile(s, a.file)).ToArray();
            for (int i = 0; i < also.Length; i++)
            {
                if (also[i] == null) return "missing AI/" + k.also[i].file + (s.root == null ? " (choose the folder that holds both Database and AI)" : "");
                if (also[i].size != k.also[i].size) return k.also[i].file + " differs from the supported disc (size)";
            }
            try
            {
                using (var h = SHA256.Create())
                {
                    foreach (var (f, sha) in new[] { (files[1], k.databaseSha256), (files[3], k.sceneSha256), (files[4], k.tdfSha256) })
                        if (sha != null)                                                    // (the compound has no race line)
                        if (Bin.Hex(h.ComputeHash(s.volume.Read(f, cancel)), 0, 32) != sha) return f.Name + " differs from the supported disc";
                    for (int i = 0; i < also.Length; i++)
                        if (Bin.Hex(h.ComputeHash(s.volume.Read(also[i], cancel)), 0, 32) != k.also[i].sha256) return also[i].Name + " differs from the supported disc";
                }
            }
            catch (AliveImportException ex) { return ex.Message; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return "can't be read: " + ex.Message; }
            return null;
        }

        /// The custom track converted from this track before, relative to tracksFolder: Mods/Tracks/Untamed/<short> or <short>-v<n> (the
        /// hand-built releases) holding a level file set; the highest version when there are several. null: none (or no tracks folder).
        public static string InstalledFolder(string tracksFolder, UntamedKnown k)
        {
            if (string.IsNullOrEmpty(tracksFolder)) return null;
            try
            {
                if (!Directory.Exists(tracksFolder)) return null;
                string dir = Directory.GetDirectories(tracksFolder).FirstOrDefault(d => string.Equals(Path.GetFileName(d), TracksSubfolder, StringComparison.OrdinalIgnoreCase));
                if (dir == null) return null;
                var name = new Regex("^" + Regex.Escape(k.shortName) + @"(?:-v(\d+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                string best = null; int bestVersion = -1;
                foreach (var d in Directory.GetDirectories(dir))
                {
                    var m = name.Match(Path.GetFileName(d));
                    if (!m.Success) continue;
                    bool level;
                    try { level = Directory.EnumerateFiles(d, "*.dx9.level").Any(); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { continue; }   // (a dangling link, an unreadable folder)
                    if (!level) continue;
                    int version = m.Groups[1].Success && int.TryParse(m.Groups[1].Value, out int n) ? n : 0;
                    if (version > bestVersion) { best = d; bestVersion = version; }
                }
                return best == null ? null : Path.GetFileName(dir) + "/" + Path.GetFileName(best);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        /// Mods/Tracks' Untamed folder in any case (null: none, or it can't be read).
        static string UntamedFolder(string tracksFolder)
        {
            if (string.IsNullOrEmpty(tracksFolder)) return null;
            try
            {
                if (!Directory.Exists(tracksFolder)) return null;
                return Directory.GetDirectories(tracksFolder).FirstOrDefault(d => string.Equals(Path.GetFileName(d), TracksSubfolder, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        /// The track this importer made of a disc track, relative to tracksFolder ("Untamed/norton"): the folder named by the short name that
        /// holds the import manifest. null: none.
        public static string ImportedFolder(string tracksFolder, UntamedKnown k)
        {
            string dir = UntamedFolder(tracksFolder);
            if (dir == null) return null;
            try
            {
                string d = Directory.GetDirectories(dir).FirstOrDefault(x => string.Equals(Path.GetFileName(x), k.shortName, StringComparison.OrdinalIgnoreCase));
                return d != null && File.Exists(Path.Combine(d, ManifestName)) ? Path.GetFileName(dir) + "/" + Path.GetFileName(d) : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        /// The copies of a track installed by hand, relative to tracksFolder: Untamed/<short>-v<n> (hand-built releases) holding a
        /// level file set, the highest version first. The importer never changes them.
        public static List<string> HandInstalled(string tracksFolder, UntamedKnown k)
        {
            var found = new List<(int version, string rel)>();
            string dir = UntamedFolder(tracksFolder);
            if (dir == null) return new List<string>();
            try
            {
                var name = new Regex("^" + Regex.Escape(k.shortName) + @"-v(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                foreach (var d in Directory.GetDirectories(dir))
                {
                    var m = name.Match(Path.GetFileName(d));
                    if (!m.Success) continue;
                    bool level;
                    try { level = Directory.EnumerateFiles(d, "*.dx9.level").Any(); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { continue; }
                    if (level) found.Add((int.TryParse(m.Groups[1].Value, out int n) ? n : 0, Path.GetFileName(dir) + "/" + Path.GetFileName(d)));
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return found.OrderByDescending(x => x.version).Select(x => x.rel).ToList();
        }

        // ------------------------------------------------------------------------------------------------ where a track is imported to

        static string ChildIgnoreCase(string dir, string name)
        {
            if (!Directory.Exists(dir)) return null;
            return Directory.GetDirectories(dir).FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));
        }

        static bool IsLink(string path)
        {
            try { return (File.Exists(path) || Directory.Exists(path)) && ReflexFs.IsLink(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        /// The folder a track is imported into: Mods/Tracks' Untamed folder and the track's folder in it (named by its short name), each as it is named on the
        /// disk (any case), else as the import creates it. rel: relative to tracksFolder ("Untamed/norton").
        static void Destination(string tracksFolder, UntamedKnown k, out string untamed, out string dest, out string rel)
        {
            untamed = ChildIgnoreCase(tracksFolder, TracksSubfolder) ?? Path.Combine(tracksFolder, TracksSubfolder);
            dest = ChildIgnoreCase(untamed, k.shortName) ?? Path.Combine(untamed, k.shortName);
            rel = Path.GetFileName(untamed) + "/" + Path.GetFileName(dest);
        }

        /// Why no track at all can be imported into this tracks folder (null: they can): Mods/Tracks/Untamed is a file, or a link to
        /// another folder. Throws what the file system throws.
        static string UntamedFolderProblem(string untamed)
        {
            string shown = "Mods/Tracks/" + Path.GetFileName(untamed);
            if (File.Exists(untamed)) return shown + " is a file, not a folder; move or delete it to import the Untamed tracks";
            if (IsLink(untamed)) return shown + " is a symbolic link to another folder; the importer writes nothing through a link";
            return null;
        }

        /// Why the import can't write a track's folder (null: it can): the one test of the list (UntamedTrackSource.inTheWay) and of
        /// the import, which asks it before it converts the track. Throws what the file system throws.
        static string DestinationProblem(string untamed, string dest, string rel, UntamedKnown k)
        {
            string problem = UntamedFolderProblem(untamed);
            if (problem != null) return problem;
            string shown = "Mods/Tracks/" + rel;
            if (IsLink(dest)) return shown + " is a symbolic link to another folder; the importer writes nothing through a link";
            if (File.Exists(dest)) return shown + " is a file; move or delete it to import " + k.name;
            // a folder of the player's own (no import manifest), whatever it holds: never replaced
            if (Directory.Exists(dest) && !File.Exists(Path.Combine(dest, ManifestName)))
                return shown + " is already there and was not made by this importer; move or delete that folder to import " + k.name;
            return null;
        }

        /// Why the import can't write a track's folder Mods/Tracks/Untamed/<short> (null: it can, or there is no tracks folder, or it
        /// can't be read now: the import says so).
        public static string DestinationProblem(string tracksFolder, UntamedKnown k)
        {
            if (string.IsNullOrEmpty(tracksFolder)) return null;
            try
            {
                Destination(tracksFolder, k, out string untamed, out string dest, out string rel);
                return DestinationProblem(untamed, dest, rel, k);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        /// The tracks converted before (the library card), in the table's order.
        public static List<UntamedKnown> Installed(string tracksFolder) =>
            KnownTracks.GroupBy(k => k.shortName, StringComparer.Ordinal).Select(g => g.First()).Where(k => InstalledFolder(tracksFolder, k) != null).ToList();
    }
}
