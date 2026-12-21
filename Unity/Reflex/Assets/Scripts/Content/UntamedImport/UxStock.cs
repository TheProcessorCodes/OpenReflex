// MX vs ATV Untamed converter, foundation: the stock Reflex content the converter builds on, read from the player's own Reflex library
// (IUxLibrary: an original install or the client's game files). The Python reference keeps copies under templates/ (stock-lib, reflex-lib,
// stock-SX_FortDodge), built once from the install by ux_stocklib.py --fetch, reflex-lib/build_lib.py and ux_base.ensure_stock_copy; here
// the same bytes are produced on demand and checked against the same md5 pins. Only names, source levels, sizes and md5s are in this file.
//   ux_stocklib   UxStock.Has / Get / Record / Prototype          (tuff blocks, the water kit, the two base-gap textures, 2 prototypes)
//   ux_common     UxStock.LibShaderBytes / LibMaterialBytes / LibPrototype / LibTemplate   (reflex-lib: 8 shaders, 8 exemplar materials,
//                 9 entity prototypes; index.json's per-template facts the materials stage reads)
//   ux_base       UxStock.StockPins / BaseFile / BaseSet            (the clone bases SX_FortDodge and NAT_Bedford: their four files)
//   templates     UxTemplateNames                                   (asset names of a template database: the stages' clash checks;
//                 UxTemplateNames.Pinned: the constant tables a UxStock carries, so no template database is needed)
using System;
using System.Collections.Generic;
using System.IO;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    /// templates/stock-lib/index.json 'assets' row: '<name>.<type>' -> source level, md5, bytes, in_fortdodge.
    public sealed class UxStockAsset
    {
        public readonly string key, name, type, source, md5; public readonly int bytes; public readonly bool inFortDodge;
        public UxStockAsset(string key, string source, string md5, int bytes, bool inFortDodge)
        {
            this.key = key; int dot = key.LastIndexOf('.'); name = key.Substring(0, dot); type = key.Substring(dot + 1);
            this.source = source; this.md5 = md5; this.bytes = bytes; this.inFortDodge = inFortDodge;
        }
        /// The index.json record (key order as ux_stocklib writes it; write_json sorts keys anyway).
        public JObj Record() => new JObj().Set("source", source).Set("md5", md5).Set("bytes", (long)bytes).Set("in_fortdodge", inFortDodge);
    }

    /// templates/stock-lib-trees/index.json 'types' row (--forest-species stock): a stock SpeedTree type, the stock level whose forest holds it,
    /// that forest asset, its billboard atlas pair (diffuse, normal) and the type's own assets ('<name>.<type>', in the index order).
    public sealed class UxStockTreeType
    {
        public readonly string name, source, forest, atlasD, atlasN; public readonly string[] assets;
        public UxStockTreeType(string name, string source, string forest, string atlasD, string atlasN, string[] assets)
        { this.name = name; this.source = source; this.forest = forest; this.atlasD = atlasD; this.atlasN = atlasN; this.assets = assets; }
    }

    /// A one-entity SceneChunk prototype (stock-lib and reflex-lib index.json 'prototypes' rows): where the stock entity is.
    public sealed class UxStockPrototype
    {
        public readonly string rsdata, file, level, subScene, md5; public readonly int chunk, indexInChunk, bytes; public readonly long entityId;
        public UxStockPrototype(string rsdata, string file, string level, string subScene, int chunk, int indexInChunk, long entityId, string md5, int bytes)
        {
            this.rsdata = rsdata; this.file = file; this.level = level; this.subScene = subScene; this.chunk = chunk; this.indexInChunk = indexInChunk;
            this.entityId = entityId; this.md5 = md5; this.bytes = bytes;
        }
        public string SourceScene => level + ".dx9.scene";
    }

    /// templates/reflex-lib/index.json 'templates' row (the facts the materials stage reads; the analysis lists are not kept).
    public sealed class UxLibTemplate
    {
        public readonly string name, sourceSet, sourcePackage, exemplar, exemplarPackage, shaderMd5, exemplarMd5, shadersForm, vsEntry, vsSkinEntry, psEntry;
        public readonly int shaderBytes, exemplarBytes, numTextures;
        /// textures: the exemplar's texture names; userSamplers: user_samplers_register_order; samplers: samplers_register_order as
        /// (register 's0', sampler name) pairs.
        public readonly string[] textures, userSamplers; public readonly KeyValuePair<string, string>[] samplers;
        public UxLibTemplate(string name, string sourceSet, string sourcePackage, string exemplar, string exemplarPackage, string shaderMd5, int shaderBytes,
            string exemplarMd5, int exemplarBytes, string shadersForm, string vsEntry, string vsSkinEntry, string psEntry, int numTextures,
            string[] textures, string[] userSamplers, string[] samplerPairs)
        {
            this.name = name; this.sourceSet = sourceSet; this.sourcePackage = sourcePackage; this.exemplar = exemplar; this.exemplarPackage = exemplarPackage;
            this.shaderMd5 = shaderMd5; this.shaderBytes = shaderBytes; this.exemplarMd5 = exemplarMd5; this.exemplarBytes = exemplarBytes;
            this.shadersForm = shadersForm; this.vsEntry = vsEntry; this.vsSkinEntry = vsSkinEntry; this.psEntry = psEntry; this.numTextures = numTextures;
            this.textures = textures; this.userSamplers = userSamplers;
            samplers = new KeyValuePair<string, string>[samplerPairs.Length / 2];
            for (int i = 0; i < samplers.Length; i++) samplers[i] = new KeyValuePair<string, string>(samplerPairs[2 * i], samplerPairs[2 * i + 1]);
        }
        /// The index.json fields this row carries, in a JObj (lists as List<object>; samplers_register_order as [register, name] pairs).
        public JObj Index()
        {
            var sro = new List<object>(); foreach (var kv in samplers) sro.Add(new List<object> { kv.Key, kv.Value });
            return new JObj().Set("source_set", sourceSet).Set("source_package", sourcePackage).Set("exemplar", exemplar).Set("exemplar_package", exemplarPackage)
                .Set("shader_md5", shaderMd5).Set("shader_bytes", (long)shaderBytes).Set("exemplar_md5", exemplarMd5).Set("exemplar_bytes", (long)exemplarBytes)
                .Set("shaders_form", shadersForm).Set("vs_entry", vsEntry).Set("vs_skin_entry", vsSkinEntry).Set("ps_entry", psEntry)
                .Set("num_textures", (long)numTextures).Set("textures", new List<object>(textures)).Set("user_samplers_register_order", new List<object>(userSamplers))
                .Set("samplers_register_order", sro).Set("material_file", "materials/" + name + ".material");
        }
    }

    /// {type: {lower name: name}} of the assets a template database lists (ux_textures.template_texture_names, ux_collision.
    /// template_collis_names, ux_materials.template_asset_names): the stages' name-clash checks.
    public sealed class UxTemplateNames
    {
        /// type -> lower name -> name, in database order (a repeated lower name keeps the LAST spelling, as the Python dict assignment).
        public readonly Dictionary<string, Dictionary<string, string>> byType = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        public readonly string slot;
        public UxTemplateNames(string slot, byte[] database)
        {
            this.slot = slot;
            var db = new UxBxml(database);
            int pk = db.Find(0, "Packages");
            UxBin.Require(pk >= 0, "template database without Packages");
            foreach (int p in db.FindAll(pk, "Package"))
                foreach (int a in db.FindAll(p, "Asset"))
                {
                    string type = db.AttrStr(a, "type"), name = db.AttrStr(a, "name");
                    if (!byType.TryGetValue(type, out var d)) byType[type] = d = new Dictionary<string, string>(StringComparer.Ordinal);
                    d[UxCommon.PyLower(name)] = name;
                }
        }
        /// A constant table: (type, name) pairs.
        public UxTemplateNames(string slot, IEnumerable<(string type, string name)> names)
        {
            this.slot = slot;
            foreach (var (type, name) in names)
            {
                if (!byType.TryGetValue(type, out var d)) byType[type] = d = new Dictionary<string, string>(StringComparer.Ordinal);
                d[UxCommon.PyLower(name)] = name;
            }
        }
        // The stages (ux_textures, ux_materials, ux_collision) ask the DE sketch slot ('sx': templates/sx-sketch-slot1) and the HuCkiT
        // free-ride slot ('fr': templates/huckit-freeride-slot1) whether a name is taken: a taken name gets the 'UX_' prefix, and an
        // Editor_Default* name both hold is used as it is. The current stock-base build still names its stage outputs by those two
        // tables (the stock base's own names are checked later, by the builder, against the SX_FortDodge package), so they decide
        // asset names. A player's Reflex library has neither slot. These are the only names of the two databases (962 and 341 assets)
        // that any asset of the 12 supported levels, or any fixed name the stages ask for, meets: 17 and 8 names, all stock Reflex
        // names. With them every lookup of the 12 levels gives the full tables' answer.
        static readonly (string type, string name)[] PinnedSx =
        {
            ("collis", "Editor_Default"),
            ("material", "Camera"), ("material", "CameraPersonClothes"), ("material", "Editor_Default"),
            ("shader", "Editor_Default"), ("shader", "Water"),
            ("surface", "BillboardQuad"),
            ("texture", "Camera"), ("texture", "CameraPersonClothes"), ("texture", "Editor_Default"), ("texture", "Editor_Default_Black"),
            ("texture", "Editor_Default_BlackAlpha"), ("texture", "Editor_Default_Gray"), ("texture", "Editor_Default_White"), ("texture", "LightFlare"),
            ("texture", "WaterFoam"), ("texture", "WaterPressure"),
        };
        static readonly (string type, string name)[] PinnedFr =
        {
            ("collis", "Editor_Default"), ("material", "Editor_Default"), ("shader", "Editor_Default"),
            ("texture", "Editor_Default"), ("texture", "Editor_Default_Black"), ("texture", "Editor_Default_BlackAlpha"), ("texture", "Editor_Default_Gray"),
            ("texture", "Editor_Default_White"),
        };
        /// The constant name table of a template kind ('sx' or 'fr'): what the pipeline uses when it has only the disc and the stock
        /// Reflex library (UxStock fills templateNames with these).
        public static UxTemplateNames Pinned(string kind)
        {
            switch (kind)
            {
                case "sx": return new UxTemplateNames("Beta_Sx_Track_Slot_1", PinnedSx);
                case "fr": return new UxTemplateNames("Beta_Track_Slot_1", PinnedFr);
            }
            throw new UxException("no pinned template names for kind " + kind);
        }
        static readonly Dictionary<string, string> s_none = new Dictionary<string, string>();
        /// names[type] ({} when the template has no asset of the type).
        public Dictionary<string, string> Of(string type) => byType.TryGetValue(type, out var d) ? d : s_none;
        /// names[type].get(name.lower()).
        public string Find(string type, string name) => Of(type).TryGetValue(UxCommon.PyLower(name), out var n) ? n : null;
    }

    /// The stock content of the converter, from the player's library.
    public sealed class UxStock
    {
        public readonly IUxLibrary library;
        readonly object _gate = new object();
        readonly Dictionary<string, byte[]> _cache = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        /// U.TEMPLATE_DIR's template names by kind ('sx': the DE sketch slot, 'fr': the HuCkiT free-ride slot). Not part of a Reflex library:
        /// filled with the constant tables UxTemplateNames.Pinned (enough for the 12 supported levels); the stage tests replace them
        /// with the reference's full template databases (see core/plan/UNTAMED_CONVERT.md, template names).
        public readonly Dictionary<string, UxTemplateNames> templateNames = new Dictionary<string, UxTemplateNames>(StringComparer.Ordinal);

        public UxStock(IUxLibrary library)
        {
            this.library = library;
            templateNames["sx"] = UxTemplateNames.Pinned("sx"); templateNames["fr"] = UxTemplateNames.Pinned("fr");
        }

        static UxStockAsset A(string key, string source, string md5, int bytes, bool inFd) => new UxStockAsset(key, source, md5, bytes, inFd);

        // ------------------------------------------------------------------------------------------ ux_stocklib
        /// templates/stock-lib/index.json 'assets' and the rows of its overlays (stock-lib-mm, stock-lib-fmx), in key order. The nationals' rows
        /// (ux_stocklib.EXTRA, NAT_OVERLAY_EXTRA: wraps the sponsor rule picks for the worlds, the NAT_Stillwater glass for --material-map) are
        /// named by no stadium or arena, so their builds are unchanged.
        public static readonly UxStockAsset[] Assets =
        {
            A("Editor_Default_BlackAlpha.texture", "FR_Gibson", "614640fef5177a31581c9222d2b5b9b3", 1496, false),
            A("Editor_Default_Gray.texture", "SX_Manchester", "e540c2e8d3e4aaa5b20ffade49962a1b", 68, false),
            A("FR_Gibson_Particles.partattr", "FR_Gibson", "3dd963e4db651b1e784bd3598b8b9ef3", 59590, false),
            A("FR_Gibson_Particles.particle", "FR_Gibson", "65b6ea7021617769a897f62e586bb014", 28619, false),
            A("FR_Gibson_Particles.texture", "FR_Gibson", "0919ace7de5a432d57343687187291d6", 1398272, false),
            A("GL_HB_Corner_FNL.texture", "SX_FortDodge", "ef153d1a14b53ba47e1d07e3df187f60", 699188, true),
            A("GL_HB_Double_FNL.texture", "SX_FortDodge", "894805627c2eba251708884eab790eae", 699188, true),
            A("GL_HB_Single_FNL.texture", "SX_FortDodge", "9e0acc6b201a0feb71676afcebdaa7da", 699188, true),
            A("GL_HB_Wedge_FNL.texture", "SX_FortDodge", "eb5b33d03e2a211af9cb855ad133cd02", 699188, true),
            A("GL_HayBale_Corner.model", "SX_FortDodge", "47052ca8bd1ed6c4206c5bbf44e4a8b1", 356, true),
            A("GL_HayBale_Corner.surface", "SX_FortDodge", "314128aba2e286db7f46e39224103156", 4336, true),
            A("GL_HayBale_Corner_COL.collis", "SX_FortDodge", "5584d86dc77640eaa460889b4585933e", 820, true),
            A("GL_HayBale_Double.model", "SX_FortDodge", "43d56641be4dbd7f4c735fc42e919738", 358, true),
            A("GL_HayBale_Double.surface", "SX_FortDodge", "525851b8fcfbca81f2024d4b74562739", 3132, true),
            A("GL_HayBale_Double_COL.collis", "SX_FortDodge", "60cccd5c25395f574f06f949ff450039", 116, true),
            A("GL_HayBale_Single.model", "SX_FortDodge", "ae3d32b6dd2f2db173e75842dcdc32ef", 356, true),
            A("GL_HayBale_Single.surface", "SX_FortDodge", "5a06c4f1e5c17e8593d203dae2c71242", 2362, true),
            A("GL_HayBale_Single_COL.collis", "SX_FortDodge", "e8606b0d4e0e60b063a7c0a5b09e16ea", 116, true),
            A("GL_HayBale_Wedge.model", "SX_FortDodge", "7d269f21e22469cad2ebbf39a28e4ef2", 354, true),
            A("GL_HayBale_Wedge.surface", "SX_FortDodge", "2007f6a52f39ce7892d218ade751b2cd", 2834, true),
            A("GL_HayBale_Wedge_COL.collis", "SX_FortDodge", "31783275eba30013cb40304e50bf81ba", 292, true),
            A("GL_Haybale_T1.model", "SX_FortDodge", "8c51c2af209908a495d3a88fe179d491", 352, true),
            A("GL_Haybale_T1.surface", "SX_FortDodge", "90d8019ef54f0dbf4928b46dca570355", 3216, true),
            A("GL_Haybale_T1_COL.collis", "SX_FortDodge", "e188ccac7cc58f01d3c46b77873228ae", 292, true),
            A("HB_Corner_Cernics.material", "SX_FortDodge", "53c24afe4400f3325eb3e336c7ddcea7", 1056, true),
            A("HB_Corner_DG.material", "SX_FortDodge", "fb207411e22c94df3c590c710b333e34", 1051, true),
            A("HB_Corner_FMF.material", "SX_FortDodgeB", "cd114dab992a29f4e1dec1e288032fa2", 1052, false),
            A("HB_Corner_Hiper.material", "SX_FortDodge", "bc678ad063afcba5c5fde2931510f716", 1054, true),
            A("HB_Corner_PitPassRadio.material", "SX_KingstonB", "477b7eda5d3c042b863d07d77e985101", 1061, false),
            A("HB_Corner_ProCircuit.material", "SX_ManchesterB", "46aeb312fea08f8677f93c72541ddbe3", 1059, false),
            A("HB_Corner_ScaryFast.material", "SX_FortDodgeB", "dc664985076dd99d4c146604ceb06e10", 1058, false),
            A("HB_Corner_Shift.material", "SX_FortDodge", "950e188f86ce95ad4b0b9a800b3e952a", 1054, true),
            A("HB_Corner_TroyLeeDesigns.material", "SX_Kingston", "c9ab128adbb72c4cb166db582febdfc8", 1063, false),
            A("HB_Double_AlpineStars.material", "SX_FortDodgeB", "cdc04d624a0dbcb73edb1efa9b72d19b", 1060, false),
            A("HB_Double_Answer.material", "SX_FortDodge", "e84ae860d05202bec8dfcf8dccd5e674", 1055, true),
            A("HB_Double_Bell.material", "SX_Springfield", "1b76ffab8b9c6347a84a13be4ba7553e", 1053, false),
            A("HB_Double_BigGun.material", "FMX_Springfield", "98dd647d7cabf3ce8ce2a17b846b0485", 1055, false),
            A("HB_Double_BlingStar.material", "FMX_BuenaVista", "f38b5b5f0dc44f211762cfffa15ce123", 1058, false),
            A("HB_Double_Cernics.material", "SX_FortDodge", "5abfee7eb932fde56f0cd84b753416a7", 1056, true),
            A("HB_Double_DG.material", "SX_FortDodge", "7aa1e197920807683d8bd36865132c57", 1051, true),
            A("HB_Double_EVS.material", "SX_Manchester", "1d83d944cd8ba626ad31d162830ff19b", 1052, false),
            A("HB_Double_FLY.material", "SX_KingstonB", "34688bed0e4b9fe6068a878651082fd5", 1052, false),
            A("HB_Double_FMF.material", "SX_FortDodgeB", "a08846c44a94b2df94911f051c1a66b6", 1052, false),
            A("HB_Double_Gaerne.material", "FMX_BuenaVista", "f258800fbe267d1a3622930dd4739f10", 1055, false),     // Nationals (ux_stocklib.EXTRA)
            A("HB_Double_Hiper.material", "SX_FortDodge", "16f397fe152430520d0053bce37022a9", 1054, true),
            A("HB_Double_KTM.material", "SX_Kingston", "08c0b724c75baac8d0439bcd622f5bdb", 1052, false),
            A("HB_Double_Kenda.material", "SX_Manchester", "1b4a6b839bbf3d808400ef69db59e9f0", 1054, false),
            A("HB_Double_MSR.material", "SX_KingstonB", "9f6a01245ca622f7e0c341e3c4a935fb", 1052, false),
            A("HB_Double_Oakley.material", "SX_Springfield", "04e01063c8c08363bb50af0c5961c692", 1055, false),
            A("HB_Double_PartsUnlimited.material", "SX_Kingston", "f05cc91f62023530749d7ceed1b8087f", 1063, false),
            A("HB_Double_PitPassRadio.material", "SX_FortDodgeB", "c015c79c46ff4d5a875b74faa83f3100", 1061, false),
            A("HB_Double_ProCircuit.material", "SX_ManchesterB", "9731dba4b294350037684c8a5d1ab9d6", 1059, false),
            A("HB_Double_RaceTech.material", "SX_Manchester", "469ec4f5a92c1a2023bb20d27269d43b", 1057, false),
            A("HB_Double_Renthal.material", "FMX_BuenaVistaB", "d9a963b1a3d0dad17dbc06326e2b82d0", 1056, false),
            A("HB_Double_ScaryFast.material", "SX_FortDodgeB", "41324ddac98847ce005e576708472a7e", 1058, false),
            A("HB_Double_Shift.material", "SX_FortDodge", "23a9e68ff452209a76d9bf66320c04ce", 1054, true),
            A("HB_Double_Sidi.material", "SX_FortDodge", "9fc24da6b6fbcba3556460b0ba077e8f", 1053, true),
            A("HB_Double_Spy.material", "SX_SpringfieldB", "4ce0dec6c1f4ca05379f006132090ea9", 1052, false),
            A("HB_Double_TroyLeeDesigns.material", "SX_Kingston", "d578a8ec5e69e4b8f412261fc4266d06", 1063, false),
            A("HB_Double_Yoshimura.material", "SX_Manchester", "61a6e6ff2768d86198ba4319cc0028ba", 1058, false),
            A("HB_Single_AlpineStars.material", "SX_FortDodgeB", "22977273f5cb16d7a52b9ee478c848a7", 1050, false),
            A("HB_Single_Answer.material", "SX_FortDodge", "decb2bdf89b2d56d968965988ef865fa", 1045, true),
            A("HB_Single_BigGun.material", "NAT_RenneB", "c0b84063215bcdf1dc848c2944f55a18", 1045, false),
            A("HB_Single_BlingStar.material", "FMX_BuenaVistaB", "702fa87396efc9f9b4c394a8178906af", 1048, false),
            A("HB_Single_Cernics.material", "SX_FortDodge", "aa8fc72e44bda35df9e361996c284cab", 1046, true),
            A("HB_Single_DG.material", "SX_FortDodge", "1631dff710adc978030279b48b7b767c", 1041, true),
            A("HB_Single_DuncanRacing.material", "NAT_Bedford", "4617f9e36d59dac53193483c0f8f62f4", 1051, false),
            A("HB_Single_EVS.material", "SX_Springfield", "e26daab8742fe7fa06e3fc9da073f15e", 1042, false),
            A("HB_Single_FLY.material", "SX_KingstonB", "c15908b5fc897f469cee4cae3692eac7", 1042, false),
            A("HB_Single_FMF.material", "SX_FortDodgeB", "4d06dccdf662d459d6c00f85e7953da3", 1042, false),
            A("HB_Single_KTM.material", "SX_Kingston", "97051d23f4d6a117b3f47ee881614489", 1042, false),
            A("HB_Single_Kenda.material", "SX_Manchester", "66f79017a9d2c1dffe738946df3e44e9", 1044, false),
            A("HB_Single_Laegers.material", "FMX_BuenaVistaB", "44918c02fbdbb5d3636aa4918e42c968", 1046, false),
            A("HB_Single_MSR.material", "SX_KingstonB", "db3d041d33cfc0027f425670a191871c", 1042, false),
            A("HB_Single_Oakley.material", "SX_Springfield", "2631a4948e9323935236dccf5a5123ef", 1045, false),
            A("HB_Single_PartsUnlimited.material", "SX_Kingston", "e558637b3eef5367059c92c6a61194f7", 1053, false),
            A("HB_Single_PitPassRadio.material", "SX_KingstonB", "3e7fd2021ffaf07125973dd2204c7459", 1051, false),
            A("HB_Single_ProCircuit.material", "SX_ManchesterB", "56ec2a392ae35d2c745736eaeb400bfd", 1049, false),
            A("HB_Single_RKRacing.material", "NAT_RenneB", "ab755ca75b68b3febdcdbba58c7cd426", 1047, false),
            A("HB_Single_RaceTech.material", "FMX_BuenaVistaB", "fe56d61cdb9995d4a470243abfc9912c", 1047, false),
            A("HB_Single_Renthal.material", "FMX_BuenaVistaB", "15f3fda9896ac5a38e867af3dcca4a50", 1046, false),
            A("HB_Single_ScaryFast.material", "SX_FortDodgeB", "6b463bcd0104c7a47973dd5a7234627e", 1048, false),
            A("HB_Single_Shift.material", "SX_FortDodge", "5b352f393f52caec2ff2da97d032cd6a", 1044, true),
            A("HB_Single_Sidi.material", "SX_FortDodge", "b2c43378fb0cdde183d8a4be5f43fb71", 1043, true),
            A("HB_Single_SmithOptics.material", "FMX_Dover", "1e22afbaab5e73fc5133d6fdb6ae8b01", 1050, false),
            A("HB_Single_Spy.material", "SX_SpringfieldB", "6332920ab5e928d760e7c318073e55ff", 1042, false),
            A("HB_Single_TroyLeeDesigns.material", "SX_Kingston", "c5be85efa6d6c7aac88dd4a8dda2b099", 1053, false),
            A("HB_Single_Yoshimura.material", "SX_Manchester", "1f305e27526ec0aac91e99fb3797bdea", 1048, false),
            A("HB_Wedge_Cernics.material", "SX_FortDodge", "b2b3155d96f9f3aca0fbba0b65adce74", 1055, true),
            A("HB_Wedge_DG.material", "SX_FortDodge", "d8a0f824041a93118ee5bc705c01f7cf", 1050, true),
            A("HB_Wedge_FMF.material", "SX_FortDodgeB", "eef0c44705d70b9e8c08040191100792", 1051, false),
            A("HB_Wedge_Hiper.material", "SX_FortDodge", "f211e6e74cc32bb4bffaa9389a4e31bc", 1053, true),
            A("HB_Wedge_PitPassRadio.material", "SX_KingstonB", "cd2c9c25217121c30cd07d92c4369774", 1060, false),
            A("HB_Wedge_ProCircuit.material", "SX_ManchesterB", "ae85c362fc6c726dd14653acae8aa96e", 1058, false),
            A("HB_Wedge_ScaryFast.material", "SX_FortDodgeB", "c213c0ded9c26067e06e579bd136925b", 1057, false),
            A("HB_Wedge_Shift.material", "SX_FortDodge", "73639d1048ab6f3721b677e242624447", 1053, true),
            A("HB_Wedge_TroyLeeDesigns.material", "SX_Kingston", "87daa886a9ee0100c54fe2b540bb91a9", 1062, false),
            A("Lambert_Haybale_Test.shader", "SX_FortDodge", "a282dd117d3b8d845461e607912c628c", 6365, true),
            A("Nat_Sw_DeckBuilding_Glass.material", "NAT_Stillwater", "6f72461e199467c68d349737d539d7b6", 1313, false),     // Nationals (ux_stocklib.EXTRA)
            A("SP_Acerbis.texture", "NAT_Concord", "ce89fc877d66b029132222f8031c132f", 21992, false),     // Freestyle arenas (ux_stocklib.FMX_EXTRA)
            A("SP_Alba.texture", "FMX_BuenaVista", "8310a80989a5f08a0eaac4f1ad10910b", 21992, false),     // Nationals (ux_stocklib.NAT_OVERLAY_EXTRA, overlay)
            A("SP_AlpineStars.texture", "SX_FortDodgeB", "70d352bb3c0a15f0b7a9806fb6c2c7af", 21992, false),
            A("SP_Answer.texture", "SX_FortDodge", "99e2ed19c3d99d4d36463fb95abc4624", 21992, true),
            A("SP_Bell.texture", "SX_Kingston", "6e07073a63abe6402ddced6f85533188", 21992, false),
            A("SP_BigGun.texture", "Ctrl_AmbientAnimation", "c397910db62472655fd1a39be2279d8b", 21992, false),
            A("SP_BlingStar.texture", "FMX_BuenaVista", "362a2c3d2c407ba7cc9faddc86a9ed8f", 21992, false),
            A("SP_Blur.texture", "Ctrl_AmbientAnimation", "30b0bde98ac7cd6f22b84035093b3606", 21992, false),
            A("SP_Cernics.texture", "SX_FortDodge", "78a423965cdb94f61b152e868e38087f", 21992, true),
            A("SP_DG.texture", "SX_FortDodge", "b66e9f6bce62ab59c7a0f1df930a9e27", 21992, true),
            A("SP_DuncanRacing.texture", "Ctrl_AmbientAnimation", "6999f859a1b452351b913d6dbc832e42", 21992, false),
            A("SP_EVS.texture", "SX_Manchester", "012244b50c23af646bd14cb16587ab46", 21992, false),
            A("SP_Excel.texture", "Ctrl_AmbientAnimation", "947984b5fbedd83d1c4997589c679802", 21992, false),
            A("SP_FLY.texture", "SX_Kingston", "9b7448cee3894eaea5f7b8e23ad7c990", 21992, false),
            A("SP_FMF.texture", "SX_Kingston", "1822ad3c202d083e795d1a4686a0a307", 21992, false),
            A("SP_FactoryConnection.texture", "FMX_BuenaVista", "74b53bd6afb2aba8b0191fc191c9d9f2", 21992, false),     // Freestyle arenas (ux_stocklib.FMX_EXTRA)
            A("SP_Fox.texture", "Ctrl_AmbientAnimation", "2105d1165ecdcfec83569cd0ee3ef5fe", 21992, false),
            A("SP_Gaerne.texture", "FMX_BuenaVista", "09c67c09524c1061d0fcdb6c6d9d1c21", 21992, false),     // Nationals (ux_stocklib.EXTRA)
            A("SP_Hiper.texture", "SX_FortDodge", "87f3664f8b968ec634bd90db4327cfa8", 21992, true),
            A("SP_HydroDynamics.texture", "NAT_Concord", "f716e4f7310a2344701919ef983de7d2", 21992, false),     // Nationals (ux_stocklib.NAT_OVERLAY_EXTRA, overlay)
            A("SP_IMSRoll.texture", "NAT_Bedford", "ab3998001ae4bc18cd9a979380631bd8", 21992, false),     // Freestyle arenas (ux_stocklib.FMX_EXTRA)
            A("SP_KTM.texture", "SX_Kingston", "7ebdb04c3749201798d3f2a63de10620", 21992, false),
            A("SP_Kenda.texture", "SX_Manchester", "54e3da94a4340c2b252ebfc00cfcb286", 21992, false),
            A("SP_Laegers.texture", "FMX_BuenaVistaB", "5097a197206aafff00ee9677c776bac4", 21992, false),
            A("SP_MSR.texture", "SX_Kingston", "ddd9cc975bae976b953b303c26d2f992", 21992, false),
            A("SP_Maxxis.texture", "Ctrl_AmbientAnimation", "fa8c1bfeaa5316eea81182e254e5ba0a", 21992, false),
            A("SP_Oakley.texture", "SX_Springfield", "c165fe1d3b7aaeeee7ba1aba4a966542", 21992, false),
            A("SP_OneIndustries.texture", "Ctrl_AmbientAnimation", "994d19cc59c32303475db858513bda22", 21992, false),
            A("SP_PartsUnlimited.texture", "SX_Kingston", "f7a0cab1b33713d60e963df08796add9", 21992, false),
            A("SP_Pep.texture", "NAT_BedfordB", "89e06ea01eb2d04ed8dcc266ddad44a5", 21992, false),     // Nationals (ux_stocklib.NAT_OVERLAY_EXTRA, overlay)
            A("SP_PitPassRadio.texture", "SX_Kingston", "82ccdd1484d2da7f0f8eb2a8d5b43e53", 21992, false),
            A("SP_ProArmor.texture", "TRX_Verde", "5751e478b50353d3fc5a74ce7d015353", 21992, false),     // Nationals (ux_stocklib.EXTRA)
            A("SP_ProCircuit.texture", "SX_ManchesterB", "0603ef2d3731f3f2724282c9b45de44c", 21992, false),
            A("SP_RKRacing.texture", "Ctrl_AmbientAnimation", "2be7fa6d3c450d531e83902272286da4", 21992, false),
            A("SP_RaceTech.texture", "SX_FortDodge", "acf58d9f160e074f909832be62c35826", 21992, true),
            A("SP_Renthal.texture", "FMX_BuenaVistaB", "c1c5cda27752622d7cb01ced01d76ae4", 21992, false),
            A("SP_Sano.texture", "FMX_Springfield", "87813206178dd4eca417238ce21b95b3", 21992, false),     // Nationals (ux_stocklib.NAT_OVERLAY_EXTRA, overlay)
            A("SP_ScaryFast.texture", "SX_FortDodgeB", "265dc682657f10417f02c1e1dfe9c3c6", 21992, false),
            A("SP_Scott.texture", "FMX_BuenaVistaB", "c92018f1fa2bde9c6f13bc74163bab17", 21992, false),     // Freestyle arenas (ux_stocklib.FMX_EXTRA)
            A("SP_Shift.texture", "SX_FortDodge", "fbaa7373d7bd4818a5ddb6470002d812", 21992, true),
            A("SP_Sidi.texture", "SX_FortDodge", "c9db972d39600c25eb74a42025d35249", 21992, true),
            A("SP_SixSixOne.texture", "SX_Kingston", "7b2f66a5c7985b19b9824078a917b989", 21992, false),     // Minimoto (ux_stocklib.MM_EXTRA)
            A("SP_SmithOptics.texture", "FMX_Dover", "0adc69bdcdf29c7ffc02929e79a12b4b", 21992, false),
            A("SP_Spy.texture", "SX_SpringfieldB", "0505bcd0139638c842c0e09df442f67a", 21992, false),
            A("SP_TagMetals.texture", "NAT_BedfordB", "62ed0a00b523b0daa69350015be602cb", 21992, false),     // Nationals (ux_stocklib.NAT_OVERLAY_EXTRA, overlay)
            A("SP_Thor.texture", "NAT_Concord", "0c40542e50bc2c2c53ba4b4d90ff0985", 21992, false),     // Nationals (ux_stocklib.NAT_OVERLAY_EXTRA, overlay)
            A("SP_TroyLeeDesigns.texture", "SX_Kingston", "d899e09d814e255cd7eb5bb2fcddbf90", 21992, false),
            A("SP_Yoshimura.texture", "SX_Manchester", "c164e6d1244b6d400d74832594d6bc05", 21992, false),
            A("SX_FD_90_Black.texture", "NAT_Stillwater", "bec26efc04d32ce0302aae1b37bd777c", 2856, true),     // Nationals (ux_stocklib.EXTRA)
            A("Template_Glass_Transperant.shader", "NAT_Stillwater", "670595f1025d134e85ba66d5e1e4bd38", 5285, true),     // Nationals (ux_stocklib.EXTRA)
            A("Template_Trackside_Haybale_FNL.shader", "SX_FortDodge", "4ea72dde1e71a2c8eab2f13039f0fd92", 6365, true),
            A("Water.shader", "FR_Alpine", "729778b88ebc4c47f20d51338e82bd21", 36974, false),
            A("WaterFoam.texture", "FR_Alpine", "85ac67c5fa6c19d3db3e38c7ec1fbcb1", 2856, false),
            A("WaterPressure.texture", "FR_Gibson", "f0bae62b6519a9b264a67ad88f986f35", 2856, false),
            A("Water_Wake.shader", "FR_Gibson", "41180df4c528a8b791b27ff7bbb700d9", 1812, false),
        };
        // ------------------------------------------------------------------------------------------ stock-lib-trees (ux_forest)
        /// templates/stock-lib-trees/index.json (ux_forest.py --fetch-trees, --forest-species stock): the 226 assets of the 25 stock tree types
        /// (trees, materials, textures, shaders, collision, the forests and billboard atlases they come from), in the index's key order. A shader
        /// that differs between stock levels is pinned to the first level's copy (its source here).
        public static readonly UxStockAsset[] TreeAssets =
        {
            A("CoconutPalmBark.texture", "PX_Laguna", "06688b31e4698f0a78336b434fc9d0cf", 174936, false),
            A("CoconutPalmBark_Normal.texture", "PX_Laguna", "4d57d3b4b749b8c9742737abf0075247", 349728, false),
            A("Eco_HoneyMesquite_Br.material", "FR_Gibson", "e7b8f38e9aafceb10e2aaa6187252aa9", 1550, false),
            A("Eco_HoneyMesquite_Fr.material", "FR_Gibson", "149c3fb6f0f42570cf1b6468b0bf64ff", 1378, false),
            A("Eco_HoneyMesquite_Lf.material", "FR_Gibson", "8dfd2595c8d8234252e0682be797a266", 1385, false),
            A("Eco_Saguaro.tree", "FR_Gibson", "e64fc7840e054a5c88c9303ae015edec", 28447, false),
            A("Eco_Saguaro_Br.material", "FR_Gibson", "77d0c44517b7dc5aa032d442febbbd36", 1727, false),
            A("Eco_Saguaro_H.collis", "FR_Gibson", "8299effce7a8fd564acd21f618ba3697", 268, false),
            A("FR_AL_AmerElmMossy1.tree", "FR_Alpine", "1b328d011b8b7b344133a12df281b402", 48129, false),
            A("FR_AL_AmerElmMossy1_Br.material", "FR_Alpine", "3a418764de47058a56f0ca0ce6512664", 1547, false),
            A("FR_AL_AmerElmMossy1_Br.texture", "FR_Alpine", "4e3326746d41fd2f9459f2c005421c51", 174936, false),
            A("FR_AL_AmerElmMossy1_BrNm.texture", "FR_Alpine", "7e289925e32e421533a708a8543c660d", 1398252, false),
            A("FR_AL_AmerElmMossy1_CM_Diffuse.texture", "FR_Alpine", "b9a85f0e21f804db69e2e6a63d3d2f73", 349688, false),
            A("FR_AL_AmerElmMossy1_H.collis", "FR_Alpine", "0a7b16b13356b2b3658b2cd5cd798a83", 108, false),
            A("FR_AL_AmerElmMossy1_Lf.material", "FR_Alpine", "08d8f988d7edc678b4bdca9db64ffd36", 1385, false),
            A("FR_AL_AmerElmMossy1_S.collis", "FR_Alpine", "db231c5ab4afeb906bfb5c793982b817", 180, false),
            A("FR_AL_BigLfMple1.tree", "FR_Alpine", "49c2c4ace04c68b01d425849aea9d435", 34496, false),
            A("FR_AL_BigLfMple1_Br.material", "FR_Alpine", "83101e3ba7cb2d4c0f4f06b89bfdd8d8", 1541, false),
            A("FR_AL_BigLfMple1_Br.texture", "FR_Alpine", "5cd0e1bee2ad6b6eaa545aac182d4b23", 174936, false),
            A("FR_AL_BigLfMple1_BrNm.texture", "FR_Alpine", "62fad89a111890137d4c8ada3450a76a", 5592564, false),
            A("FR_AL_BigLfMple1_CM_Diffuse.texture", "FR_Alpine", "4c4f29e718e8ff358170a14118469482", 349688, false),
            A("FR_AL_BigLfMple1_H.collis", "FR_Alpine", "fb0a5a5ca8c78072258408199da7a28b", 108, false),
            A("FR_AL_BigLfMple1_Lf.material", "FR_Alpine", "3ca859a84610f8a18e4ae31113d45333", 1382, false),
            A("FR_AL_BigLfMple1_S.collis", "FR_Alpine", "9a59485e1dc712a855ffda1e0f4aa4d1", 104, false),
            A("FR_AL_Eco.forest", "FR_Alpine", "423cc555cb4e934727a08da83f087a67", 305066, false),
            A("FR_AL_Eco10.texture", "FR_Alpine", "f563b9b2b30a493afd5fe956f5316845", 349728, false),
            A("FR_AL_Eco_D.texture", "FR_Alpine", "d82e6c5f12c24e1b59a351c47077451f", 11185008, false),
            A("FR_AL_Eco_N.texture", "FR_Alpine", "bd63ea070501f20ced3db0b428549725", 11185008, false),
            A("FR_AL_EuroWhtBrch1.tree", "FR_Alpine", "1adf7f6336eecb7cea0a65f1c0dfd4e7", 41039, false),
            A("FR_AL_EuroWhtBrch1_Br.material", "FR_Alpine", "3aef081a5aad531b27354c399aa788f2", 1724, false),
            A("FR_AL_EuroWhtBrch1_Br.texture", "FR_Alpine", "ea7287fc1bb6213055137c2276effadc", 174936, false),
            A("FR_AL_EuroWhtBrch1_BrDe.texture", "FR_Alpine", "d901e8b15e0b037201f6901c08f85491", 174936, false),
            A("FR_AL_EuroWhtBrch1_BrNm.texture", "FR_Alpine", "815397ab175f36b12bd37984bc774445", 1398252, false),
            A("FR_AL_EuroWhtBrch1_CM_Diffuse.texture", "FR_Alpine", "b0f2b0e3a2d5e2ff9a642cf9979d4524", 699232, false),
            A("FR_AL_EuroWhtBrch1_Fr.material", "FR_Alpine", "8bea3bc755da81e8bb7226d2a92bd1e5", 1377, false),
            A("FR_AL_EuroWhtBrch1_H.collis", "FR_Alpine", "48b658f35f9a914c2c06516b2458c407", 348, false),
            A("FR_AL_EuroWhtBrch1_Lf.material", "FR_Alpine", "a2bbaab12a32c11b786374ed097b4ac9", 1377, false),
            A("FR_AL_EuroWhtBrch1_S.collis", "FR_Alpine", "4f8021dc6a4d7ab85568b6c64911f324", 256, false),
            A("FR_AL_RiverBirchBark_Df.texture", "FR_Alpine", "a46169e3b36be383f7a6db6dd7f268dc", 174936, false),
            A("FR_AL_RiverBirchBark_Nm.texture", "FR_Alpine", "5628c581ce61bac7a8dc08ba504fc3a7", 5592564, false),
            A("FR_AL_RiverBirch_Br.material", "FR_Alpine", "73b017d9225a58c40067756a4088a1bb", 1547, false),
            A("FR_AL_RiverBirch_Fr.material", "FR_Alpine", "e94e984020d054d235b4066e83b01aed", 1379, false),
            A("FR_AL_RiverBirch_Lf.material", "FR_Alpine", "940fc473c98a1d5c474c883bc7afed18", 1386, false),
            A("FR_AL_RiverBirch_Lrg_CM_Diffuse.texture", "FR_Alpine", "0decb1a081bd2bc1ae0891ef584b50a2", 349688, false),
            A("FR_AL_RiverBirch_Med.tree", "FR_Alpine", "2c095b63992bf99fc25e7c94e284afc9", 61735, false),
            A("FR_AL_RiverBirch_Med_H.collis", "FR_Alpine", "71a0c5744535a1c78b79dcf01aa487ec", 108, false),
            A("FR_AL_RiverBirch_Med_S.collis", "FR_Alpine", "01161a12dcde40dd15e6145745ff3ded", 180, false),
            A("FR_AL_WesternRedCedarBark.texture", "FR_Alpine", "afe87374f01a3a488555cd2ab6373478", 174936, false),
            A("FR_AL_WesternRedCedarBark_Nm.texture", "FR_Alpine", "825c027688e3c0eb5572a7b75767e504", 1398252, false),
            A("FR_AL_WstrnRdCdr_Br.material", "FR_Alpine", "404d333e36792dc4560a6006422910a7", 1554, false),
            A("FR_AL_WstrnRdCdr_Dead1.tree", "FR_Alpine", "39ab665df8e750fd647bd5c2db3c2e41", 23475, false),
            A("FR_AL_WstrnRdCdr_Dead1_H.collis", "FR_Alpine", "8f75a5ec962f5247de25dc99dd45c7eb", 108, false),
            A("FR_AL_WstrnRdCdr_Fr.material", "FR_Alpine", "eda05625bd4d02d99836118d1cfbd8ee", 1379, false),
            A("FR_AL_WstrnRdCdr_Lf.material", "FR_Alpine", "494bb29d8925247a73db3415a1816318", 1386, false),
            A("FR_AL_WstrnRdCdr_Med_CM_Diffuse.texture", "FR_Alpine", "efe5e2668e08d1a13597e01e8d003443", 699232, false),
            A("FR_GI_Broom_Med.tree", "FR_Gibson", "fd1fb8c976ab7ea064711239a047b959", 19757, false),
            A("FR_GI_Broom_Med_CM_Diffuse.texture", "FR_Gibson", "09f47d09998b89f237500b1da25deed9", 349688, false),
            A("FR_GI_Broom_Med_Fr.material", "FR_Gibson", "b02dbbcf98e8dd590a87733a48bb4575", 1374, false),
            A("FR_GI_Broom_Med_S.collis", "FR_Gibson", "7d784abb72df2ccf646d206a99429811", 104, false),
            A("FR_GI_Eco01.texture", "FR_Gibson", "6de82273e728c5d350e5f40e118cc4e8", 349728, false),
            A("FR_GI_Eco02.texture", "FR_Gibson", "7d66142bdd44458782d530ecebd6cef4", 349728, false),
            A("FR_GI_Eco03.texture", "FR_Gibson", "6185ce99ca90590bc862fd379e440024", 349728, false),
            A("FR_GI_Ecosystem.forest", "FR_Gibson", "0aaf5fcc7615d2c81f393746920db446", 330184, false),
            A("FR_GI_Ecosystem_D.texture", "FR_Gibson", "5925314f7f93138aa80eb98291b5b692", 5592584, false),
            A("FR_GI_Ecosystem_N.texture", "FR_Gibson", "622b59c44e50facceb39193dbe0a3e26", 5592584, false),
            A("FR_GI_HoneyMesquite.tree", "FR_Gibson", "f89671a867b934b5a8e353450b033f52", 48917, false),
            A("FR_GI_HoneyMesquiteBark.texture", "FR_Gibson", "9ba9c9ce24c2839aba02055489688199", 174936, false),
            A("FR_GI_HoneyMesquiteBark_Nm.texture", "FR_Gibson", "32954eda1826207d92a31140d57deb47", 349668, false),
            A("FR_GI_HoneyMesquite_CM_Diffuse.texture", "FR_Gibson", "aed5b281b23b0542469c7060a1bd8bfe", 1398272, false),
            A("FR_GI_HoneyMesquite_H.collis", "FR_Gibson", "9cbbc338c7d1a05f33cfe200a55928b3", 108, false),
            A("FR_GI_HoneyMesquite_S.collis", "FR_Gibson", "2e021cc9912ac44729ec7b23ba4086aa", 256, false),
            A("FR_GI_Saguaro_Med_Br.texture", "FR_Gibson", "4b815fc344947fc103e25268cff7dd2c", 174912, false),
            A("FrailejonSkin.texture", "TRX_Verde", "1a95ca0fedd48ac52d916b96ca99fd84", 43832, false),
            A("FrailejonSkin_Normal.texture", "TRX_Verde", "3fa1d6cad4c991c3a4e484b8567a3523", 87536, false),
            A("HorseChestnutBark_Normal.texture", "NAT_Concord", "06ddaede3aa7b6f628fed8b00b64b940", 1398312, false),
            A("NAT_CO_Eco.forest", "NAT_Concord", "9646958881e37c995efbcef9a60cdc43", 83121, false),
            A("NAT_CO_Eco02.texture", "NAT_Concord", "ef6c4fe2dbd7f4f2390b88b43a901fbb", 349728, false),
            A("NAT_CO_Eco03.texture", "NAT_Concord", "b18f1249a8d7e01598ee54a1fd2bbef1", 349728, false),
            A("NAT_CO_Eco05.texture", "NAT_Concord", "5ace938131276f3fe3c612e130ade68b", 349728, false),
            A("NAT_CO_Eco_D.texture", "NAT_Concord", "289a81ab7d71df8b52fa43ad273c3ca1", 5592584, false),
            A("NAT_CO_Eco_N.texture", "NAT_Concord", "5289330483679352b0270ac0c4d50915", 5592584, false),
            A("NAT_CO_HorseChestnut.tree", "NAT_Concord", "3d5bd18318d9db20b85dd22e17ec27ef", 56496, false),
            A("NAT_CO_HorseChestnutBark.material", "NAT_Concord", "3ef6cdb3161d875134f61b56c49e65b8", 1549, false),
            A("NAT_CO_HorseChestnutBark.texture", "NAT_Concord", "10472a114ff7db14211dbc74a4e6d051", 11080, false),
            A("NAT_CO_HorseChestnutLeaves.material", "NAT_Concord", "e02edf898cb5088c5d7722a863bf5649", 1386, false),
            A("NAT_CO_HorseChestnut_CM_Diffuse.texture", "NAT_Concord", "0bb99a8d8ed9b4d480ff470f491cbdb7", 699232, false),
            A("NAT_CO_HorseChestnut_H.collis", "NAT_Concord", "c5653e712913e960e6154fc0104a6f88", 108, false),
            A("NAT_CO_HorseChestnut_S.collis", "NAT_Concord", "e28b23654641e71f6db5b7064dc44214", 180, false),
            A("NAT_CO_SilverMaple.tree", "NAT_Concord", "8f415a368822d0b0a24409be645c22f8", 74066, false),
            A("NAT_CO_SilverMapleBark.material", "NAT_Concord", "47dae5e6d1a29682c2317a0eacffe02b", 1545, false),
            A("NAT_CO_SilverMapleBark.texture", "NAT_Concord", "fcecd8abcdd51e18bf2bca3d373e7b18", 11080, false),
            A("NAT_CO_SilverMapleFrond.material", "NAT_Concord", "2109dea0c4c6e744a214b713edcdcd7e", 1377, false),
            A("NAT_CO_SilverMapleLeaves.material", "NAT_Concord", "afe3d8c55c53176b84a488cc09674a15", 1384, false),
            A("NAT_CO_SilverMaple_CM_Diffuse.texture", "NAT_Concord", "4d9dba130b3240b2abf74ab4562e1c7d", 699232, false),
            A("NAT_CO_SilverMaple_H.collis", "NAT_Concord", "47c86b44f4738e0c05eb8e5aa57f92e4", 108, false),
            A("NAT_CO_SilverMaple_S.collis", "NAT_Concord", "e750f08f06687ac468411617a4bfdc2d", 180, false),
            A("NAT_CO_Weed.material", "NAT_Concord", "c249c3f4a2f48c5a7521f117b7afc1fe", 1371, false),
            A("NAT_CO_Weeds.tree", "NAT_Concord", "324b7b1e9982832b872d39a4de8fd7ad", 19243, false),
            A("NAT_CO_Weeds_CM_Diffuse.texture", "NAT_Concord", "bbedc341f1922d4bb2aa92c6f54272f8", 349688, false),
            A("NAT_DA_Eco.forest", "NAT_DLC05_Dalton", "a446a64b0dab610edd68c9d9ded4c872", 76589, false),
            A("NAT_DA_Eco00.texture", "NAT_DLC05_Dalton", "2f72b65bedad5f6c14d8f5110742bfcd", 349728, false),
            A("NAT_DA_Eco02.texture", "NAT_DLC05_Dalton", "9089b6df9050be45e2ecc5e8980232a7", 349728, false),
            A("NAT_DA_Eco_D.texture", "NAT_DLC05_Dalton", "e8e31fc22403dc30331dde4094f3dcbe", 22369808, false),
            A("NAT_DA_Eco_N.texture", "NAT_DLC05_Dalton", "2502cb1abd13b3cd42cbd018218acb76", 22369808, false),
            A("NAT_DA_WeepingWillow.tree", "NAT_DLC05_Dalton", "7b8d80084cfc6a7fefb747a75b90c612", 39305, false),
            A("NAT_DA_WeepingWillowBark_Normal.texture", "NAT_DLC05_Dalton", "51c74071557f79f9750bcf3cd6ed2374", 349668, false),
            A("NAT_DA_WeepingWillowWide_S.collis", "NAT_DLC05_Dalton", "2720f3b9ad516681e775e08e56721128", 332, false),
            A("NAT_DA_WeepingWillow_Br.material", "NAT_DLC05_Dalton", "1002ef721a9840a3f5540eb9d9cc4911", 1556, false),
            A("NAT_DA_WeepingWillow_CM_Diffuse.texture", "NAT_DLC05_Dalton", "a88b117b95f37bc32c7396eab1a55aae", 349688, false),
            A("NAT_DA_WeepingWillow_Fn.material", "NAT_DLC05_Dalton", "613d28e93a9ffc6d9a65bad5f471c13d", 1379, false),
            A("NAT_DA_WeepingWillow_H.collis", "NAT_DLC05_Dalton", "03b92ea86692cd1e752293df4f33cd98", 348, false),
            A("NAT_DA_WhiteOak.tree", "NAT_DLC05_Dalton", "4b607747228796dfa09644da4e04ce9f", 45043, false),
            A("NAT_DA_WhiteOak_CM_Diffuse.texture", "NAT_DLC05_Dalton", "42a3557418a153ed112923c85a46723d", 699232, false),
            A("NAT_DA_WhiteOak_Fn.material", "NAT_DLC05_Dalton", "d9d817dcc6684574a8cdfc1702d08ce7", 1374, false),
            A("NAT_DA_WhiteOak_Lv.material", "NAT_DLC05_Dalton", "5fbdb4a3bc0b53ef888ec3c3c05fdaf0", 1374, false),
            A("NAT_RN_A_EcoSystem.forest", "NAT_Renne", "395186ffd516fed5011dc2b9bd61f8cf", 84810, false),
            A("NAT_RN_A_EcoSystem_D.texture", "NAT_Renne", "8b65f2f589d00b3890bde3cd7af7d9a4", 2796392, false),
            A("NAT_RN_A_EcoSystem_N.texture", "NAT_Renne", "65f5edc175b587771d93de6ebc570402", 2796392, false),
            A("NAT_RN_Brush2_S.collis", "NAT_Renne", "71357bb0bd5e6cc6b4fd3339f7211601", 104, false),
            A("NAT_RN_Creosote.material", "NAT_Renne", "9400ff5b1312a35f2cf8d0d750278e81", 1374, false),
            A("NAT_RN_Creosote.tree", "NAT_Renne", "2ab1cecdade17f5e1134549d120fe25e", 16199, false),
            A("NAT_RN_Creosote_CM_Diffuse.texture", "NAT_Renne", "1bdfccc31f7c77c3171c91f7eed06dbe", 87536, false),
            A("NAT_RN_Mesquite.tree", "NAT_Renne", "cad97616dbf8adb97e76aed6ccbf6a4f", 63219, false),
            A("NAT_RN_MesquiteBark.material", "NAT_Renne", "0b77a82817a33c3f641ceb3f8e630aee", 1541, false),
            A("NAT_RN_MesquiteBark.texture", "TRX_Verde", "1897e12c2987839edba976aba1b4f076", 43856, false),
            A("NAT_RN_MesquiteBarkNM.texture", "TRX_Verde", "d18f5596ae68d1825209c485afbcca2f", 349668, false),
            A("NAT_RN_MesquiteFrond.material", "NAT_Renne", "825b6844bc2d15778e6632052e626bed", 1374, false),
            A("NAT_RN_MesquiteLeaves.material", "NAT_Renne", "abed42c091ef81c889dac2833da9c6e5", 1381, false),
            A("NAT_RN_Mesquite_CM_Diffuse.texture", "NAT_Renne", "d34ce9b988e4968cfe3a0669fbeecd55", 1398272, false),
            A("NAT_RN_Mesquite_H.collis", "NAT_Renne", "6c92f9696c9de6be7c8e70edde5d8c8b", 108, false),
            A("NAT_RN_Mesquite_S.collis", "NAT_Renne", "2cc0bd1d01800e4025bdf06a78bb724e", 180, false),
            A("NAT_ST_Eco.forest", "NAT_Stillwater", "c77a8d4d689b2885a27e144d60831966", 46183, false),
            A("NAT_ST_Eco_D.texture", "NAT_Stillwater", "251e4bdd6431a6f21c17cf28c25ba779", 5592624, false),
            A("NAT_ST_Eco_N.texture", "NAT_Stillwater", "f63b91ca0ac2d869c16ecf0fc349561f", 5592624, false),
            A("Nat_Da_WeepingWillowBark.texture", "NAT_DLC05_Dalton", "f34ecb58ea9fcb9a5588e93559e8962d", 43856, false),
            A("Nat_ST_B_WhiteOakBark.texture", "NAT_DLC05_Dalton", "55e1ae9e991ec1216e8a95631fff5607", 174936, false),
            A("Nat_ST_B_WhiteOakFron_02.texture", "NAT_Stillwater", "1ab44e58577a35c31f5492b5bd8e4178", 174912, false),
            A("Nat_ST_Eco00.texture", "NAT_Stillwater", "949a2dc2a34f913ab8caf0c121280b9d", 349728, false),
            A("PX_LA_B_Aloe.material", "PX_Laguna", "34ca8f695bc1a2bf1255eeff38bf7c70", 1371, false),
            A("PX_LA_B_Aloe.tree", "PX_Laguna", "fcb6a21f9e1615887c091235f072d263", 31890, false),
            A("PX_LA_B_Aloe_CM_Diffuse.texture", "PX_Laguna", "a414bd7393942dab88ba6bb87dc76cfc", 174936, false),
            A("PX_LA_B_Coconut.material", "PX_Laguna", "130a3bfc5c67d66819f17dfd0185e5f4", 1538, false),
            A("PX_LA_B_Coconut_Fn.material", "PX_Laguna", "f3bdd2799c3f4ce9ed4a09299ea653bb", 1371, false),
            A("PX_LA_B_Coconut_Lv.material", "PX_Laguna", "575cd054e69d62233962528142051feb", 1371, false),
            A("PX_LA_B_Palm.tree", "PX_Laguna", "0fcd139317a01aeea75a5b552b6adada", 24115, false),
            A("PX_LA_B_Palm_CM_Diffuse.texture", "PX_Laguna", "adf4d871b2e5d0344bb66494e62c2f90", 699232, false),
            A("PX_LA_Eco.forest", "PX_Laguna", "75efe5208bf51c65a6d7a5806505e8fc", 63443, false),
            A("PX_LA_Eco02.texture", "PX_Laguna", "e69c11791c72c1f96ed0fc57c1821662", 174912, false),
            A("PX_LA_Eco03.texture", "PX_Laguna", "ce4723d636b285c6d242d65fdc92d403", 87576, false),
            A("PX_LA_Eco_D.texture", "PX_Laguna", "551d2d7abdbcb5d90e4acdf5a2ffd601", 11185008, false),
            A("PX_LA_Eco_N.texture", "PX_Laguna", "24e797aa1ddef86d71c4a58bef2536ca", 11185008, false),
            A("SaguaroCactus_Skin_Detail.texture", "FR_Gibson", "27905d8fe87b8548dfaf98ba7fd2da07", 349688, false),
            A("SaguaroCactus_Skin_Normal.texture", "FR_Gibson", "baec665776c5f423eb3605c057200e9d", 349688, false),
            A("SilverMapleBark_Normal.texture", "NAT_Concord", "ca030f8556a29af69fb57961d91a92bf", 1398312, false),
            A("TRN_HA_Fern1.material", "TRX_Halifax", "9058c204ce46f1b327cad373e9d1a022", 1371, false),
            A("TRX_HA_A_Eco.forest", "TRX_Halifax", "7259708eb4baa50780452e5c77fc631f", 116924, false),
            A("TRX_HA_A_Eco02.texture", "TRX_Halifax", "71383fa2103ddb3b06fe25163b02a28d", 349728, false),
            A("TRX_HA_A_Eco05.texture", "TRX_Halifax", "02c0bc71b021eb57d1edf5b9eef9c897", 349728, false),
            A("TRX_HA_A_Eco_D.texture", "TRX_Halifax", "f82eeacd80f6fbe94e6c5489e0486821", 11185008, false),
            A("TRX_HA_A_Eco_N.texture", "TRX_Halifax", "7983501a5f8927a9c8b504a55995f094", 11185008, false),
            A("TRX_HA_Fern1.tree", "TRX_Halifax", "4dd12c3598eef4ed752678d23d93e4f4", 16354, false),
            A("TRX_HA_Fern1_CM_Diffuse.texture", "TRX_Halifax", "dc892be492a66a6c5ae415f6af9d32b6", 87536, false),
            A("TRX_HA_Fern1_S.collis", "TRX_Halifax", "e8d50eaf8e31f25a528207528eb7e338", 104, false),
            A("TRX_HA_RedCedar.tree", "TRX_Halifax", "a4469a34c3c02b27a3b4050e1271a7c6", 69582, false),
            A("TRX_HA_RedCedarBark.material", "TRX_Halifax", "45d067ca89806c1be70746cba0547c52", 1541, false),
            A("TRX_HA_RedCedarBark.texture", "TRX_Halifax", "2ed051675d1e460f556ddb4e6755de11", 43856, false),
            A("TRX_HA_RedCedarBarkNM.texture", "TRX_Halifax", "8fd4062cda0ac56c90680a8925c6b2a8", 349668, false),
            A("TRX_HA_RedCedarFrond.material", "TRX_Halifax", "d5e7953a28eb21b2f97d05a4cf68f0d9", 1374, false),
            A("TRX_HA_RedCedarNeedle.material", "TRX_Halifax", "18582a00a8c44ab55b86cd233fb3a3b3", 1381, false),
            A("TRX_HA_RedCedar_CM_Diffuse.texture", "TRX_Halifax", "ea0c7cac9107b4fec7b219eb48a92f12", 699232, false),
            A("TRX_HA_RedCedar_H.collis", "TRX_Halifax", "85357499e71acef764b4e4107b2c5cea", 108, false),
            A("TRX_HA_RedCedar_S.collis", "TRX_Halifax", "d9af8b69843c0f9c4bfc5503e4f6b504", 180, false),
            A("TRX_LY_ECO01.texture", "TRX_Lynchburg", "9ecf19d04435202005048aefea7b1b05", 349728, false),
            A("TRX_LY_ECO02.texture", "TRX_Lynchburg", "5a78a7a851d9ebe9b8865fb2e28d8e30", 349728, false),
            A("TRX_LY_Eco.forest", "TRX_Lynchburg", "f0e36372358efe7905f3e82998d4e0c1", 111698, false),
            A("TRX_LY_Eco_D.texture", "TRX_Lynchburg", "907159ddddaf254b6411046500ad1583", 11185008, false),
            A("TRX_LY_Eco_N.texture", "TRX_Lynchburg", "4da35d02e0da779f71598bd18f9d6403", 11185008, false),
            A("TRX_LY_WhiteOak.tree", "TRX_Lynchburg", "a3449bf155011d5a5a83553b697de91f", 45680, false),
            A("TRX_LY_WhiteOak_02.tree", "TRX_Lynchburg", "df29b2362e98705b7f606864d3960c1b", 50001, false),
            A("TRX_LY_WhiteOak_02_CM_Diffuse.texture", "TRX_Lynchburg", "19b5b4bfb7bf0ec207a8eab66f51a518", 699232, false),
            A("TRX_LY_WhiteOak_02_H.collis", "TRX_Lynchburg", "7484b774642b20e2fbbc5c5ccd04303d", 428, false),
            A("TRX_LY_WhiteOak_02_S.collis", "TRX_Lynchburg", "8ba01b0c77d1f189aa78e324a3f4bf49", 256, false),
            A("TRX_LY_WhiteOak_03_S.collis", "TRX_Lynchburg", "495a0155a348d27395e2f533b1903765", 104, false),
            A("TRX_LY_WhiteOak_CM_Diffuse.texture", "TRX_Lynchburg", "29d1c998db6422021b9673f0e72dc51f", 699232, false),
            A("TRX_LY_WhiteOak_H.collis", "NAT_DLC05_Dalton", "63dd6b8663fe6b244d99d5bad8125979", 588, false),
            A("TRX_LY_WhiteOak_S.collis", "NAT_DLC05_Dalton", "6ffdf1ac99c119fef34a3c1cf0b71829", 256, false),
            A("TRX_Ly_WhiteOak02_Fn.material", "TRX_Lynchburg", "bfc52d5c808de2a34f3e949b31c555cd", 1377, false),
            A("TRX_Ly_WhiteOak02_Lv.material", "TRX_Lynchburg", "99ea9b9520d9822ebc097ebd40e2bf8b", 1377, false),
            A("TRX_Ly_WhiteOak_Fn.material", "TRX_Lynchburg", "84179a722c66b26ac2547166476f7e44", 1374, false),
            A("TRX_Ly_WhiteOak_Lv.material", "TRX_Lynchburg", "ce2dece18c3d166920467c9b939a20bc", 1381, false),
            A("TRX_VE_ECO00.texture", "TRX_Verde", "56f3de6a935cbda9d257f528e33f788b", 349728, false),
            A("TRX_VE_ECO01.texture", "TRX_Verde", "0c93889241d84d86594d0956b729d577", 349728, false),
            A("TRX_VE_ECO04.texture", "TRX_Verde", "6df9a671dcce181dbddeb6689bd7f0e1", 349728, false),
            A("TRX_VE_Frailejon_Bn.material", "TRX_Verde", "8ef70cac61229544c4942a143d590398", 1534, false),
            A("TRX_VE_Frailejon_fr.material", "TRX_Verde", "1f5e70acebb50214c7d53de2c4449a75", 1375, false),
            A("TRX_VE_HoneyMesquite.tree", "TRX_Verde", "2c6ca44fce68541b8d529e143e690d84", 48988, false),
            A("TRX_VE_HoneyMesquite_CM_Diffuse.texture", "TRX_Verde", "2f23f59d168a91d044cd242e239d3f75", 1398272, false),
            A("TRX_VE_HoneyMesquite_Fr.material", "TRX_Verde", "51e17e5aff67dfcd23bfc10192628107", 1379, false),
            A("TRX_VE_HoneyMesquite_H.collis", "TRX_Verde", "8de391bec0f81a306f6f1d908f385f98", 188, false),
            A("TRX_VE_HoneyMesquite_Large.tree", "TRX_Verde", "7a50bd6e4da6a9684c83243280bf87f2", 49772, false),
            A("TRX_VE_HoneyMesquite_Large_CM_Diffuse.texture", "TRX_Verde", "0ee003483496d49d9e628e19cb31958d", 1398272, false),
            A("TRX_VE_HoneyMesquite_Large_CM_Diffuse_Billboards.texture", "TRX_Verde", "d825bc5c212ea7bfa800df99b0db22a6", 699232, false),
            A("TRX_VE_HoneyMesquite_Large_H.collis", "TRX_Verde", "59d97f6f66c3b1255dc170ac5f798fcb", 188, false),
            A("TRX_VE_HoneyMesquite_Large_S.collis", "TRX_Verde", "5c0299caec9a632a137ed9b4c63211a4", 104, false),
            A("TRX_VE_HoneyMesquite_Lf.material", "TRX_Verde", "344a4504e5339c7498e12d1b548b2a0e", 1386, false),
            A("TRX_VE_HoneyMesquite_Lrg_Fr.material", "TRX_Verde", "3d46990d9fdce6afa2c4a86bdffd50ef", 1396, false),
            A("TRX_VE_HoneyMesquite_Lrg_Lf.material", "TRX_Verde", "791db8a8acfa281a07db7efa1941d8ce", 1392, false),
            A("TRX_VE_HoneyMesquite_S.collis", "TRX_Verde", "10acc009c00b01acb5a20e60cd78adce", 104, false),
            A("TRX_VE_HoneyMesquite_br.material", "TRX_Verde", "0b77a82817a33c3f641ceb3f8e630aee", 1541, false),
            A("TRX_VE_RedYucca_S.collis", "PX_Laguna", "a2fe0a5a4c05715be8b92b76b7055606", 104, false),
            A("Template_Eco_Branch_Detail_Nm.shader", "FR_Gibson", "bf89d7d3b49da4cbfd012b277789ee6c", 20062, false),
            A("Template_Eco_Branch_Nm.shader", "FR_Gibson", "fe9c917523299c1c6e21ab7845fa780a", 19674, false),
            A("Template_Eco_Frond.shader", "FR_Gibson", "fbc1414d4348f0e6b08a5751a8adb3b7", 19242, false),
            A("Template_Eco_Leaf_CamFace.shader", "FR_Gibson", "fbc1414d4348f0e6b08a5751a8adb3b7", 19242, false),
            A("Trx_Ve_Eco.forest", "TRX_Verde", "a6892cdaaf6d1c5a3325dcb3fc90379d", 175099, false),
            A("Trx_Ve_Eco_D.texture", "TRX_Verde", "b23e91241e24623e66c79583b4e59bf7", 11185008, false),
            A("Trx_Ve_Eco_N.texture", "TRX_Verde", "5127f4fc6b4710e0489437412ae15199", 11185008, false),
            A("Trx_Ve_Frailejon.tree", "TRX_Verde", "39671b26dd3016152eddb4349781d6db", 21209, false),
            A("Trx_Ve_Frailejon_CM_Diffuse.texture", "TRX_Verde", "16e200af5bd14d1c6db68762b933de30", 699232, false),
            A("Trx_Ve_Frailejon_S.collis", "TRX_Verde", "5c588be697cccd15eca75a75bf2d4614", 104, false),
            A("WhiteOakBark_Normal.texture", "NAT_DLC05_Dalton", "e6d6b131f74b4cd4b34c1f4f72d3a091", 43856, false),
            A("WhiteOak_Wntr_MedAvg.tree", "NAT_Stillwater", "8330b3c7ce9eb6caff16a9fbff8ccd68", 44036, false),
            A("WhiteOak_Wntr_MedAvg_Br.material", "NAT_DLC05_Dalton", "1f4b11cf0a89ecc317c3ae97f6bdc689", 1541, false),
            A("WhiteOak_Wntr_MedAvg_Fr.material", "NAT_Stillwater", "3137d85419f3aa4c7dc9130493d68b6c", 1372, false),
            A("WhiteOak_Wntr_MedAvg_H.collis", "NAT_Stillwater", "8127e2fc12518c5955b4432a168d312d", 348, false),
            A("WhiteOak_Wntr_MedAvg_S.collis", "NAT_Stillwater", "db722eae1d463631becd3786ae768601", 408, false),
        };
        public static readonly UxStockTreeType[] TreeTypes =
        {
            new UxStockTreeType("Eco_Saguaro", "FR_Gibson", "FR_GI_Ecosystem", "FR_GI_Ecosystem_D", "FR_GI_Ecosystem_N", new[] { "Eco_Saguaro.tree", "Eco_Saguaro_Br.material", "Eco_Saguaro_H.collis", "FR_GI_Eco02.texture", "SaguaroCactus_Skin_Normal.texture", "FR_GI_Saguaro_Med_Br.texture", "SaguaroCactus_Skin_Detail.texture", "Template_Eco_Branch_Detail_Nm.shader" }),
            new UxStockTreeType("FR_AL_AmerElmMossy1", "FR_Alpine", "FR_AL_Eco", "FR_AL_Eco_D", "FR_AL_Eco_N", new[] { "FR_AL_AmerElmMossy1.tree", "FR_AL_AmerElmMossy1_Br.material", "FR_AL_AmerElmMossy1_Lf.material", "FR_AL_AmerElmMossy1_H.collis", "FR_AL_AmerElmMossy1_S.collis", "FR_AL_AmerElmMossy1_Br.texture", "FR_AL_AmerElmMossy1_BrNm.texture", "Template_Eco_Branch_Nm.shader", "FR_AL_AmerElmMossy1_CM_Diffuse.texture", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("FR_AL_BigLfMple1", "FR_Alpine", "FR_AL_Eco", "FR_AL_Eco_D", "FR_AL_Eco_N", new[] { "FR_AL_BigLfMple1.tree", "FR_AL_BigLfMple1_Br.material", "FR_AL_BigLfMple1_Lf.material", "FR_AL_BigLfMple1_H.collis", "FR_AL_BigLfMple1_S.collis", "FR_AL_BigLfMple1_BrNm.texture", "FR_AL_BigLfMple1_Br.texture", "Template_Eco_Branch_Nm.shader", "FR_AL_BigLfMple1_CM_Diffuse.texture", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("FR_AL_EuroWhtBrch1", "FR_Alpine", "FR_AL_Eco", "FR_AL_Eco_D", "FR_AL_Eco_N", new[] { "FR_AL_EuroWhtBrch1.tree", "FR_AL_EuroWhtBrch1_Br.material", "FR_AL_EuroWhtBrch1_Fr.material", "FR_AL_EuroWhtBrch1_Lf.material", "FR_AL_EuroWhtBrch1_H.collis", "FR_AL_EuroWhtBrch1_S.collis", "FR_AL_EuroWhtBrch1_BrNm.texture", "FR_AL_EuroWhtBrch1_BrDe.texture", "FR_AL_EuroWhtBrch1_Br.texture", "Template_Eco_Branch_Detail_Nm.shader", "FR_AL_EuroWhtBrch1_CM_Diffuse.texture", "Template_Eco_Frond.shader" }),
            new UxStockTreeType("FR_AL_RiverBirch_Med", "FR_Alpine", "FR_AL_Eco", "FR_AL_Eco_D", "FR_AL_Eco_N", new[] { "FR_AL_RiverBirch_Med.tree", "FR_AL_RiverBirch_Br.material", "FR_AL_RiverBirch_Fr.material", "FR_AL_RiverBirch_Lf.material", "FR_AL_RiverBirch_Med_H.collis", "FR_AL_RiverBirch_Med_S.collis", "FR_AL_RiverBirchBark_Nm.texture", "FR_AL_RiverBirchBark_Df.texture", "Template_Eco_Branch_Nm.shader", "Template_Eco_Frond.shader", "FR_AL_RiverBirch_Lrg_CM_Diffuse.texture", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("FR_AL_WstrnRdCdr_Dead1", "FR_Alpine", "FR_AL_Eco", "FR_AL_Eco_D", "FR_AL_Eco_N", new[] { "FR_AL_WstrnRdCdr_Dead1.tree", "FR_AL_WstrnRdCdr_Br.material", "FR_AL_WstrnRdCdr_Fr.material", "FR_AL_WstrnRdCdr_Lf.material", "FR_AL_WstrnRdCdr_Dead1_H.collis", "FR_AL_Eco10.texture", "FR_AL_WesternRedCedarBark_Nm.texture", "Template_Eco_Branch_Nm.shader", "FR_AL_WesternRedCedarBark.texture", "FR_AL_WstrnRdCdr_Med_CM_Diffuse.texture", "Template_Eco_Frond.shader", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("FR_GI_Broom_Med", "FR_Gibson", "FR_GI_Ecosystem", "FR_GI_Ecosystem_D", "FR_GI_Ecosystem_N", new[] { "FR_GI_Broom_Med.tree", "FR_GI_Broom_Med_Fr.material", "FR_GI_Broom_Med_S.collis", "FR_GI_Eco03.texture", "Template_Eco_Frond.shader", "FR_GI_Broom_Med_CM_Diffuse.texture" }),
            new UxStockTreeType("FR_GI_HoneyMesquite", "FR_Gibson", "FR_GI_Ecosystem", "FR_GI_Ecosystem_D", "FR_GI_Ecosystem_N", new[] { "FR_GI_HoneyMesquite.tree", "Eco_HoneyMesquite_Br.material", "Eco_HoneyMesquite_Fr.material", "Eco_HoneyMesquite_Lf.material", "FR_GI_HoneyMesquite_H.collis", "FR_GI_HoneyMesquite_S.collis", "FR_GI_Eco01.texture", "FR_GI_HoneyMesquiteBark.texture", "FR_GI_HoneyMesquiteBark_Nm.texture", "Template_Eco_Branch_Nm.shader", "FR_GI_HoneyMesquite_CM_Diffuse.texture", "Template_Eco_Frond.shader", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("NAT_CO_HorseChestnut", "NAT_Concord", "NAT_CO_Eco", "NAT_CO_Eco_D", "NAT_CO_Eco_N", new[] { "NAT_CO_HorseChestnut.tree", "NAT_CO_HorseChestnutBark.material", "NAT_CO_SilverMapleFrond.material", "NAT_CO_HorseChestnutLeaves.material", "NAT_CO_HorseChestnut_H.collis", "NAT_CO_HorseChestnut_S.collis", "NAT_CO_Eco03.texture", "HorseChestnutBark_Normal.texture", "Template_Eco_Branch_Nm.shader", "NAT_CO_HorseChestnutBark.texture", "NAT_CO_SilverMaple_CM_Diffuse.texture", "Template_Eco_Frond.shader", "NAT_CO_HorseChestnut_CM_Diffuse.texture", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("NAT_CO_SilverMaple", "NAT_Concord", "NAT_CO_Eco", "NAT_CO_Eco_D", "NAT_CO_Eco_N", new[] { "NAT_CO_SilverMaple.tree", "NAT_CO_SilverMapleBark.material", "NAT_CO_SilverMapleFrond.material", "NAT_CO_SilverMapleLeaves.material", "NAT_CO_SilverMaple_H.collis", "NAT_CO_SilverMaple_S.collis", "NAT_CO_Eco02.texture", "SilverMapleBark_Normal.texture", "Template_Eco_Branch_Nm.shader", "NAT_CO_SilverMapleBark.texture", "NAT_CO_SilverMaple_CM_Diffuse.texture", "Template_Eco_Frond.shader", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("NAT_CO_Weeds", "NAT_Concord", "NAT_CO_Eco", "NAT_CO_Eco_D", "NAT_CO_Eco_N", new[] { "NAT_CO_Weeds.tree", "NAT_CO_Weed.material", "NAT_CO_Eco05.texture", "NAT_CO_Weeds_CM_Diffuse.texture", "Template_Eco_Frond.shader" }),
            new UxStockTreeType("NAT_DA_WeepingWillow", "NAT_DLC05_Dalton", "NAT_DA_Eco", "NAT_DA_Eco_D", "NAT_DA_Eco_N", new[] { "NAT_DA_WeepingWillow.tree", "NAT_DA_WeepingWillow_Br.material", "NAT_DA_WeepingWillow_Fn.material", "NAT_DA_WeepingWillow_H.collis", "NAT_DA_WeepingWillowWide_S.collis", "NAT_DA_Eco00.texture", "Nat_Da_WeepingWillowBark.texture", "NAT_DA_WeepingWillowBark_Normal.texture", "Template_Eco_Branch_Nm.shader", "Template_Eco_Frond.shader", "NAT_DA_WeepingWillow_CM_Diffuse.texture" }),
            new UxStockTreeType("NAT_DA_WhiteOak", "NAT_DLC05_Dalton", "NAT_DA_Eco", "NAT_DA_Eco_D", "NAT_DA_Eco_N", new[] { "NAT_DA_WhiteOak.tree", "WhiteOak_Wntr_MedAvg_Br.material", "NAT_DA_WhiteOak_Fn.material", "NAT_DA_WhiteOak_Lv.material", "TRX_LY_WhiteOak_H.collis", "TRX_LY_WhiteOak_S.collis", "NAT_DA_Eco02.texture", "WhiteOakBark_Normal.texture", "Nat_ST_B_WhiteOakBark.texture", "Template_Eco_Branch_Nm.shader", "Template_Eco_Frond.shader", "NAT_DA_WhiteOak_CM_Diffuse.texture" }),
            new UxStockTreeType("NAT_RN_Creosote", "NAT_Renne", "NAT_RN_A_EcoSystem", "NAT_RN_A_EcoSystem_D", "NAT_RN_A_EcoSystem_N", new[] { "NAT_RN_Creosote.tree", "NAT_RN_Creosote.material", "NAT_RN_Brush2_S.collis", "NAT_RN_Creosote_CM_Diffuse.texture", "Template_Eco_Frond.shader" }),
            new UxStockTreeType("NAT_RN_Mesquite", "NAT_Renne", "NAT_RN_A_EcoSystem", "NAT_RN_A_EcoSystem_D", "NAT_RN_A_EcoSystem_N", new[] { "NAT_RN_Mesquite.tree", "NAT_RN_MesquiteBark.material", "NAT_RN_MesquiteFrond.material", "NAT_RN_MesquiteLeaves.material", "NAT_RN_Mesquite_H.collis", "NAT_RN_Mesquite_S.collis", "NAT_RN_MesquiteBarkNM.texture", "NAT_RN_MesquiteBark.texture", "Template_Eco_Branch_Nm.shader", "NAT_RN_Mesquite_CM_Diffuse.texture", "Template_Eco_Frond.shader", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("PX_LA_B_Aloe", "PX_Laguna", "PX_LA_Eco", "PX_LA_Eco_D", "PX_LA_Eco_N", new[] { "PX_LA_B_Aloe.tree", "PX_LA_B_Aloe.material", "TRX_VE_RedYucca_S.collis", "PX_LA_Eco03.texture", "Template_Eco_Frond.shader", "PX_LA_B_Aloe_CM_Diffuse.texture" }),
            new UxStockTreeType("PX_LA_B_Palm", "PX_Laguna", "PX_LA_Eco", "PX_LA_Eco_D", "PX_LA_Eco_N", new[] { "PX_LA_B_Palm.tree", "PX_LA_B_Coconut.material", "PX_LA_B_Coconut_Fn.material", "PX_LA_B_Coconut_Lv.material", "PX_LA_Eco02.texture", "CoconutPalmBark.texture", "CoconutPalmBark_Normal.texture", "Template_Eco_Branch_Nm.shader", "PX_LA_B_Palm_CM_Diffuse.texture", "Template_Eco_Frond.shader" }),
            new UxStockTreeType("TRX_HA_Fern1", "TRX_Halifax", "TRX_HA_A_Eco", "TRX_HA_A_Eco_D", "TRX_HA_A_Eco_N", new[] { "TRX_HA_Fern1.tree", "TRN_HA_Fern1.material", "TRX_HA_Fern1_S.collis", "TRX_HA_A_Eco05.texture", "TRX_HA_Fern1_CM_Diffuse.texture", "Template_Eco_Frond.shader" }),
            new UxStockTreeType("TRX_HA_RedCedar", "TRX_Halifax", "TRX_HA_A_Eco", "TRX_HA_A_Eco_D", "TRX_HA_A_Eco_N", new[] { "TRX_HA_RedCedar.tree", "TRX_HA_RedCedarBark.material", "TRX_HA_RedCedarFrond.material", "TRX_HA_RedCedarNeedle.material", "TRX_HA_RedCedar_H.collis", "TRX_HA_RedCedar_S.collis", "TRX_HA_A_Eco02.texture", "TRX_HA_RedCedarBark.texture", "TRX_HA_RedCedarBarkNM.texture", "Template_Eco_Branch_Nm.shader", "Template_Eco_Frond.shader", "TRX_HA_RedCedar_CM_Diffuse.texture", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("TRX_LY_WhiteOak", "TRX_Lynchburg", "TRX_LY_Eco", "TRX_LY_Eco_D", "TRX_LY_Eco_N", new[] { "TRX_LY_WhiteOak.tree", "WhiteOak_Wntr_MedAvg_Br.material", "TRX_Ly_WhiteOak_Fn.material", "TRX_Ly_WhiteOak_Lv.material", "TRX_LY_WhiteOak_H.collis", "TRX_LY_WhiteOak_03_S.collis", "TRX_LY_ECO01.texture", "WhiteOakBark_Normal.texture", "Nat_ST_B_WhiteOakBark.texture", "Template_Eco_Branch_Nm.shader", "TRX_LY_WhiteOak_CM_Diffuse.texture", "Template_Eco_Frond.shader", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("TRX_LY_WhiteOak_02", "TRX_Lynchburg", "TRX_LY_Eco", "TRX_LY_Eco_D", "TRX_LY_Eco_N", new[] { "TRX_LY_WhiteOak_02.tree", "WhiteOak_Wntr_MedAvg_Br.material", "TRX_Ly_WhiteOak02_Fn.material", "TRX_Ly_WhiteOak02_Lv.material", "TRX_LY_WhiteOak_02_H.collis", "TRX_LY_WhiteOak_02_S.collis", "TRX_LY_ECO02.texture", "WhiteOakBark_Normal.texture", "Nat_ST_B_WhiteOakBark.texture", "Template_Eco_Branch_Nm.shader", "TRX_LY_WhiteOak_02_CM_Diffuse.texture", "Template_Eco_Frond.shader" }),
            new UxStockTreeType("TRX_VE_HoneyMesquite", "TRX_Verde", "Trx_Ve_Eco", "Trx_Ve_Eco_D", "Trx_Ve_Eco_N", new[] { "TRX_VE_HoneyMesquite.tree", "TRX_VE_HoneyMesquite_br.material", "TRX_VE_HoneyMesquite_Fr.material", "TRX_VE_HoneyMesquite_Lf.material", "TRX_VE_HoneyMesquite_H.collis", "TRX_VE_HoneyMesquite_S.collis", "TRX_VE_ECO00.texture", "NAT_RN_MesquiteBarkNM.texture", "NAT_RN_MesquiteBark.texture", "Template_Eco_Branch_Nm.shader", "TRX_VE_HoneyMesquite_CM_Diffuse.texture", "Template_Eco_Frond.shader", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("TRX_VE_HoneyMesquite_Large", "TRX_Verde", "Trx_Ve_Eco", "Trx_Ve_Eco_D", "Trx_Ve_Eco_N", new[] { "TRX_VE_HoneyMesquite_Large.tree", "TRX_VE_HoneyMesquite_br.material", "TRX_VE_HoneyMesquite_Lrg_Fr.material", "TRX_VE_HoneyMesquite_Lrg_Lf.material", "TRX_VE_HoneyMesquite_Large_H.collis", "TRX_VE_HoneyMesquite_Large_S.collis", "TRX_VE_ECO01.texture", "NAT_RN_MesquiteBarkNM.texture", "NAT_RN_MesquiteBark.texture", "Template_Eco_Branch_Nm.shader", "Template_Eco_Frond.shader", "TRX_VE_HoneyMesquite_Large_CM_Diffuse_Billboards.texture", "TRX_VE_HoneyMesquite_Large_CM_Diffuse.texture", "Template_Eco_Leaf_CamFace.shader" }),
            new UxStockTreeType("Trx_Ve_Frailejon", "TRX_Verde", "Trx_Ve_Eco", "Trx_Ve_Eco_D", "Trx_Ve_Eco_N", new[] { "Trx_Ve_Frailejon.tree", "TRX_VE_Frailejon_Bn.material", "TRX_VE_Frailejon_fr.material", "Trx_Ve_Frailejon_S.collis", "TRX_VE_ECO04.texture", "FrailejonSkin.texture", "FrailejonSkin_Normal.texture", "Template_Eco_Branch_Nm.shader", "Trx_Ve_Frailejon_CM_Diffuse.texture", "Template_Eco_Frond.shader" }),
            new UxStockTreeType("WhiteOak_Wntr_MedAvg", "NAT_Stillwater", "NAT_ST_Eco", "NAT_ST_Eco_D", "NAT_ST_Eco_N", new[] { "WhiteOak_Wntr_MedAvg.tree", "WhiteOak_Wntr_MedAvg_Br.material", "WhiteOak_Wntr_MedAvg_Fr.material", "WhiteOak_Wntr_MedAvg_H.collis", "WhiteOak_Wntr_MedAvg_S.collis", "Nat_ST_Eco00.texture", "WhiteOakBark_Normal.texture", "Nat_ST_B_WhiteOakBark.texture", "Template_Eco_Branch_Nm.shader", "Nat_ST_B_WhiteOakFron_02.texture", "Template_Eco_Frond.shader" }),
        };
        /// The md5 of the reference's templates/stock-lib-trees/index.json (the forest record's species.lib_md5).
        public const string TREE_LIB_INDEX_MD5 = "98d1812ff10dcb4ab5b72e1bef6fd27e";
        static Dictionary<string, UxStockAsset> s_trees;
        public static UxStockAsset TreeRecord(string name, string typ)
        {
            var d = s_trees;
            if (d == null) { d = new Dictionary<string, UxStockAsset>(StringComparer.Ordinal); foreach (var a in TreeAssets) d[a.key] = a; s_trees = d; }
            return d.TryGetValue(name + "." + typ, out var r) ? r : null;
        }
        public static UxStockTreeType TreeType(string name) { foreach (var t in TreeTypes) if (t.name == name) return t; return null; }
        /// ux_forest.lib_get(name, typ): a stock-lib-trees asset from its source level (md5 checked against the pin), or null when the table does
        /// not list it. The array is shared: do not modify it. Only the small ones (the forest, tree, material, collis and shader assets) stay in
        /// the cache, which lives as long as this UxStock (a whole import run): the billboard atlases (2.8-22 MB each, read once per build to be
        /// repacked) and the larger textures are read and checked on every call.
        public byte[] TreeGet(string name, string typ)
        {
            var rec = TreeRecord(name, typ);
            if (rec == null) return null;
            string what = "stock tree asset " + rec.key + " (" + rec.source + ")";
            if (rec.bytes > TREE_CACHE_MAX) return Checked(ReadStock(rec.source, name, typ), rec.md5, what);
            return Cached("stock-lib-trees/assets/" + rec.key, rec.md5, what, () => ReadStock(rec.source, name, typ));
        }
        const int TREE_CACHE_MAX = 1 << 20;

        /// templates/stock-lib/index.json 'prototypes'.
        public static readonly UxStockPrototype[] Prototypes =
        {
            new UxStockPrototype("MassiveAdEntityRSData", "prototypes/MassiveAdEntityRSData.bxml", "SX_Kingston", "SX_KingstonBase", 126, 16, 3457837, "842c9957c9803546cd389377bf5b3987", 793),
            new UxStockPrototype("WaterSystemRSData", "prototypes/WaterSystemRSData.bxml", "SX_DLC01_FreightYard", "SX_DLC01_FreightYardBase", 101, 9, 6746999, "57e58954f7230dea4ffa31b6ab533f78", 588),
        };
        /// ux_stocklib.BASE_GAPS (= ux_build_track.BASE_GAPS): template textures the converted materials name that the DE sketch carried
        /// and SX_FortDodge lacks; the builder adds them from here (Get) when a material references one and the base has no such name.
        public static readonly (string name, string type)[] BASE_GAPS = { ("Editor_Default_Gray", "texture"), ("Editor_Default_BlackAlpha", "texture") };
        /// ux_stocklib.WATER_KIT: the assets the core / client look up by name for a WaterSystemRSData (UxWater.KIT is the build order).
        public static readonly (string name, string type)[] WATER_KIT = { ("Water_Wake", "shader"), ("WaterPressure", "texture"), ("WaterFoam", "texture"), ("Water", "shader") };
        /// ux_stocklib.SPLASH_KIT (water-look round): the EC water spray takes the bike TireInWater emitters, their atlas tiles and
        /// partattr records from FR_Gibson's particle kit (UxWater.Splash).
        public static readonly (string name, string type)[] SPLASH_KIT = { ("FR_Gibson_Particles", "particle"), ("FR_Gibson_Particles", "partattr"), ("FR_Gibson_Particles", "texture") };
        /// ux_stocklib.FD_WRAPS: SX_FortDodge's own bale wraps (--tuff-wraps fortdodge).
        public static readonly string[] FD_WRAPS = { "Answer", "Cernics", "DG", "Hiper", "Shift", "Sidi" };
        static Dictionary<string, UxStockAsset> s_assets;
        static Dictionary<string, UxStockAsset> AssetIndex()
        {
            var d = s_assets;
            if (d == null) { d = new Dictionary<string, UxStockAsset>(StringComparer.Ordinal); foreach (var a in Assets) d[a.key] = a; s_assets = d; }
            return d;
        }

        /// ux_stocklib.has(name, typ).
        public static bool Has(string name, string typ) => AssetIndex().ContainsKey(name + "." + typ);
        /// ux_stocklib.record(name, typ): null when the library does not list it.
        public static UxStockAsset Record(string name, string typ) => AssetIndex().TryGetValue(name + "." + typ, out var r) ? r : null;

        /// The logical bytes of an asset of a stock level (ux_stocklib._read): null when the level has no such asset.
        public byte[] ReadStock(string level, string name, string typ)
        {
            var ts = library.OpenLevel(level);
            var a = ts.TryGet(name, typ);
            return a == null ? null : ts.ReadLogical(a);
        }

        byte[] Cached(string key, string md5, string what, Func<byte[]> make)
        {
            lock (_gate) if (_cache.TryGetValue(key, out var hit)) return hit;
            byte[] b = Checked(make(), md5, what);
            lock (_gate) _cache[key] = b;
            return b;
        }
        /// The library bytes checked against their pin (not kept).
        byte[] Checked(byte[] b, string md5, string what)
        {
            if (b == null) throw new UxException(what + " is not in the Reflex library (" + library.Describe + ")");
            string got = UxBin.Md5(b);
            if (got != md5) throw new UxException(what + " does not match its pinned md5 " + md5 + " (got " + got + ": another Reflex version?)");
            return b;
        }

        /// ux_stocklib.get(name, typ): the bytes of a library asset (md5 checked against the pin), or null when the library does not
        /// list it. The array is shared: do not modify it.
        public byte[] Get(string name, string typ)
        {
            var rec = Record(name, typ);
            if (rec == null) return null;
            return Cached("stock-lib/assets/" + rec.key, rec.md5, "stock asset " + rec.key + " (" + rec.source + ")", () => ReadStock(rec.source, name, typ));
        }

        /// ux_verify_combined.mat_info(data) (the --material-map stock-lib fallback, DESIGN 24.23): the textureName of every Texture element of a
        /// material (tree order) and the asset of its first Shaders / PixelShader element that names one (null when none does).
        public static (List<string> textures, string shader) MatInfo(byte[] material)
        {
            var tex = new List<string>(); string sh = null;
            foreach (var e in new UxBxml(material).ToTree().Iter())
            {
                if (e.tag == "Texture") tex.Add(e.AttrStr("textureName"));
                else if ((e.tag == "Shaders" || e.tag == "PixelShader") && sh == null) sh = e.AttrStr("asset");
            }
            return (tex, sh);
        }

        static UxStockPrototype Proto(UxStockPrototype[] table, string rsdata)
        {
            foreach (var p in table) if (p.rsdata == rsdata) return p;
            return null;
        }

        /// ux_stocklib._prototype_bytes / build_lib.build_prototypes: the one-entity SceneChunk of a stock entity, with the stock attr
        /// flags (encode_tree, apply_flags, to_bytes: zlib level 6).
        public byte[] PrototypeBytes(UxStockPrototype p, string group = "stock-lib")
            => Cached(group + "/" + p.file, p.md5, "prototype " + p.rsdata + " (" + p.SourceScene + ")", () => BuildPrototype(library.ReadLevelFile(p.level, "scene"), p));

        /// The prototype bytes from a stock scene file.
        public static byte[] BuildPrototype(byte[] scene, UxStockPrototype p)
        {
            List<byte[]> raw = null;
            foreach (var kv in UxPcScene.RawChunks(scene)) if (kv.Key == p.subScene) { raw = kv.Value; break; }
            if (raw == null || p.chunk >= raw.Count) throw new UxException("no chunk " + p.chunk + " of " + p.subScene + " in " + p.SourceScene);
            var sb = new UxBxml(raw[p.chunk]);
            UxBin.Require(p.indexInChunk < sb.ChildCount(0), p.SourceScene + ": chunk " + p.chunk + " has no entity " + p.indexInChunk);
            int entNode = sb.FirstChild(0) + p.indexInChunk;
            object eid = sb.Attr(entNode, "entityId");
            UxBin.Require(eid is long l && l == p.entityId, p.SourceScene + ": entity " + p.entityId + " is not at chunk " + p.chunk + " / " + p.indexInChunk);
            var flags = new List<long[]> { new long[0] };
            flags.AddRange(sb.FlagsWalk(entNode));
            var root = new UxElem("SceneChunk", null, 0, 0, null, new List<UxElem> { sb.ToTree(entNode) });
            var b2 = new UxBxml(UxBxml.EncodeTree(root, sb.version, sb.unknown));
            b2.ApplyFlags(flags);
            return b2.ToBytes();
        }

        static (UxElem entity, long version, long unknown) PrototypeElem(byte[] data, string file)
        {
            var b = new UxBxml(data);
            var chunk = b.ToTree();
            if (chunk.tag != "SceneChunk" || chunk.children.Count != 1) throw new UxException(file + " is not a one-entity SceneChunk");
            return (chunk.children[0], b.version, b.unknown);
        }

        /// ux_stocklib.prototype(rsdata): (Entity Elem, (version, unknown)) of a stock-lib prototype (md5 checked). A fresh tree each call.
        public (UxElem entity, long version, long unknown) Prototype(string rsdata)
        {
            var p = Proto(Prototypes, rsdata) ?? throw new UxException("no stock-lib prototype " + rsdata);
            return PrototypeElem(PrototypeBytes(p), p.file);
        }

        // ------------------------------------------------------------------------------------------ reflex-lib (ux_common.lib_*)
        /// templates/reflex-lib/index.json 'templates' (the 8 material templates).
        public static readonly UxLibTemplate[] LibTemplates =
        {
            new UxLibTemplate("Template_Diffuse", "SX_Kingston", "SX_KingstonBase", "AV_AmbientTire_01", "SX_KingstonBase", "68fe1a23287c72fbfbde3abddbec2f4a", 5949, "9913e37bdeaf249a09833f6b63841603", 884, "VertexShader+PixelShader", "StaticVertexShader", "SkinnedVertexShader", "SharedPixelShader", 1,
                new[] { "AV_AmbientTire_01" }, new[] { "diffuse_texture" },
                new[] { "s0", "usr_sampler_diffuse_texture", "s12", "samplerVolumeShadowMap", "s13", "samplerAmbientDirectionalLightColorRef", "s15", "samplerDynamicShadowMap" }),
            new UxLibTemplate("Template_Diffuse_AO", "SX_Kingston", "SX_KingstonBase", "GL_BoomCamCart", "SX_KingstonBase", "752321b364a482a849b6ccc8f9ef9a6d", 6101, "2d3d3cf62d6be38f999b399a465ae85f", 1168, "VertexShader+PixelShader", "StaticVertexShader", "SkinnedVertexShader", "SharedPixelShader", 2,
                new[] { "GL_BoomCartCam_AO", "GL_BoomCamCart" }, new[] { "ao_texture", "diffuse_texture" },
                new[] { "s0", "usr_sampler_ao_texture", "s1", "usr_sampler_diffuse_texture", "s12", "samplerVolumeShadowMap", "s13", "samplerAmbientDirectionalLightColorRef", "s15", "samplerDynamicShadowMap" }),
            new UxLibTemplate("Template_Diffuse_Alpha", "SX_Kingston", "SX_KingstonBase", "UI_StartCard_01", "SX_KingstonBase", "334b60c92b5210e4e231898d0cf55d77", 5913, "abb7b2d2846dd03327da6a6727e0b29e", 1081, "VertexShader+PixelShader", "StaticVertexShader", "SkinnedVertexShader", "SharedPixelShader", 2,
                new[] { "UI_StartGateCards_01", "UI_StartGateCards_01" }, new[] { "diffuse_texture", "alpha_texture" },
                new[] { "s0", "usr_sampler_diffuse_texture", "s1", "usr_sampler_alpha_texture", "s12", "samplerVolumeShadowMap", "s13", "samplerAmbientDirectionalLightColorRef", "s15", "samplerDynamicShadowMap" }),
            new UxLibTemplate("Template_Diffuse_Nrm", "SX_Kingston", "SX_KingstonBase", "MX10_256_128_A_LargeBanner", "SX_KingstonBase", "5df7d9d80159cd1d65ebb7a8e2691a29", 6133, "13edcd3410e318c9240c478e7c95e07c", 1044, "VertexShader+PixelShader", "StaticVertexShader", "SkinnedVertexShader", "SharedPixelShader", 2,
                new[] { "MX10_256X128_A", "Banner2_NM" }, new[] { "diffuse_texture", "normal_texture" },
                new[] { "s0", "usr_sampler_diffuse_texture", "s1", "usr_sampler_normal_texture", "s12", "samplerVolumeShadowMap", "s13", "samplerAmbientDirectionalLightColorRef", "s15", "samplerDynamicShadowMap" }),
            new UxLibTemplate("Template_Eco_Frond", "FR_Gibson", "FR_GibsonBase", "Eco_HoneyMesquite_Fr", "FR_GibsonBase", "fbc1414d4348f0e6b08a5751a8adb3b7", 19242, "149c3fb6f0f42570cf1b6468b0bf64ff", 1378, "VertexShader+PixelShader", "StaticVertexShader", "SkinnedVertexShader", "SharedPixelShader", 1,
                new[] { "FR_GI_HoneyMesquite_CM_Diffuse" }, new[] { "diffuse_texture" },
                new[] { "s0", "usr_sampler_diffuse_texture", "s12", "samplerVolumeShadowMap", "s13", "samplerAmbientDirectionalLightColorRef" }),
            new UxLibTemplate("Template_Prelit", "SX_Kingston", "SX_KingstonBase", "SX_KI_B_ConcreteRim_E", "SX_KingstonBase", "fa70b1c44524fd94286b3bf68fd8ddb4", 4393, "4531398543f8f98f7efec0e987d977d1", 1049, "VertexShader+PixelShader", "StaticVertexShader", "SkinnedVertexShader", "SharedPixelShader", 2,
                new[] { "SX_KI_E_Tier_LM", "SX_KI_ConcreteRim01" }, new[] { "prelit_light_ao_texture", "diffuse_base_texture" },
                new[] { "s0", "usr_sampler_prelit_light_ao_texture", "s1", "usr_sampler_diffuse_base_texture" }),
            new UxLibTemplate("Water", "FR_Alpine", "FR_AlpineBase", "FR_AL_RiverMain", "FR_AlpineBase", "729778b88ebc4c47f20d51338e82bd21", 36974, "1fe0bb92a6f3f48c4e5faefea8045bc0", 2137, "Shaders@asset", "vs_river_lod0", null, "ps_river_lod0", 1,
                new[] { "WaterFoam" }, new[] { "foam" },
                new[] { "s0", "usr_sampler_foam", "s5", "OceanWaveSampler", "s6", "WakeSampler", "s7", "RefractionSampler", "s8", "RefractionDepthSampler", "s14", "ReflectionSampler" }),
            new UxLibTemplate("crowd", "SX_Kingston", "SX_KingstonBase", "MaleCrowd02_Static_Sit_G", "SX_KingstonBase", "5e70a6ef7e0fa63955738b1d07c2e4cf", 6275, "6a0705a8fb5c7dad24308047742f3a6e", 712, "Shaders@asset", "StaticVertexShader", null, "CrowdPixelShader", 2,
                new[] { "MaleCrowd02_Static_Sit_G", "EmptyStadiumChair_G" }, new[] { "BaseMap", "EmptyChair" },
                new[] { "s0", "usr_sampler_BaseMap", "s1", "usr_sampler_EmptyChair" }),
        };
        /// templates/reflex-lib/index.json 'prototypes' (SX_Kingston entities).
        public static readonly UxStockPrototype[] LibPrototypes =
        {
            new UxStockPrototype("BillboardCrowdRSData", "prototypes/BillboardCrowdRSData.bxml", "SX_Kingston", "SX_KingstonBase", 72, 2, 1046859, "29bc72d71e871e9db302dabeb4316e17", 898),
            new UxStockPrototype("CollisionRSData", "prototypes/CollisionRSData.bxml", "SX_Kingston", "SX_KingstonBase", 119, 7, 1177132, "baaae34306214f3ff405d0492686e4a1", 1012),
            new UxStockPrototype("DistanceFogRSData", "prototypes/DistanceFogRSData.bxml", "SX_Kingston", "SX_KingstonBase", 87, 5, 1047680, "196b898acf7822f2fa8a22af084325e4", 753),
            new UxStockPrototype("ModelRSData", "prototypes/ModelRSData.bxml", "SX_Kingston", "SX_KingstonBase", 0, 8, 1749884, "14e566bba92ff5594286512240582368", 797),
            new UxStockPrototype("PhysicsRSData", "prototypes/PhysicsRSData.bxml", "SX_Kingston", "SX_KingstonBase", 2, 19, 1057504, "fb4cba7ca71070ec21e622b23f7f2821", 1303),
            new UxStockPrototype("PopDownBaleRSData", "prototypes/PopDownBaleRSData.bxml", "SX_Kingston", "SX_KingstonBase", 70, 14, 1179658, "22c280000f20f56abc21126282d793e9", 1347),
            new UxStockPrototype("PopUpBaleRSData", "prototypes/PopUpBaleRSData.bxml", "SX_Kingston", "SX_KingstonBase", 71, 1, 1179674, "80c30db5503a751df634ecdb3b8cc364", 1346),
            new UxStockPrototype("StartEntityFreeRideRSData", "prototypes/StartEntityFreeRideRSData.bxml", "SX_Kingston", "SX_KingstonFreeRide", 0, 0, 1062018, "9a0b3fed1391b3412652d7fc78c68469", 512),
            new UxStockPrototype("TriggerRSData", "prototypes/TriggerRSData.bxml", "SX_Kingston", "SX_KingstonBase", 72, 0, 4314679, "dc431bdfb06fb38f63dd1f29d8162af8", 677),
        };

        /// --lamp-glow's template (UNTAMED_NATIONALS.md M14; not one of the reference's eight, read only by a build that converts Untamed lamp
        /// programs): the stock spot-light trailer beams of SX_Kingston (also in SX_FortDodge, the same bytes), Reflex's own glow program
        /// Template_LightGlow (one user sampler, usr_sampler_diffuse s0).
        public static readonly UxLibTemplate LampGlowTemplate =
            new UxLibTemplate("Template_LightGlow", "SX_Kingston", "SX_KingstonBase", "SpotLightTrailer_Beams", "SX_KingstonBase", "2fede7528285f1ba374851eec0b6ff12", 4253,
                "66205bbc86a7614aa62484e328fd5d76", 936, "VertexShader+PixelShader", "StaticVertexShader", "SkinnedVertexShader", "SharedPixelShader", 1,
                new[] { "SpotLightTrailer_LightBeams" }, new[] { "diffuse" }, new[] { "s0", "usr_sampler_diffuse" });

        /// The free ride track paint's template (UxPartLook.TrackPaint; not one of the reference's eight, read only by a build that paints a
        /// free ride world's track materials): NAT_Bedford's own rock blend program Template_DF_X2_VXB_AO_NM, s0 the ambient occlusion map
        /// (UV1), s1 usr_sampler_diffuse_map_2 and s2 usr_sampler_diffuse_texture blended per channel by the vertex colour (s2 toward s1, UV0),
        /// s3 the normal map (UV0). The client draws it as ReflexSceneryMaterial mode 16 (lerp(s2, s1, vertex rgb) x the AO map).
        public static readonly UxLibTemplate VertexBlendTemplate =
            new UxLibTemplate("Template_DF_X2_VXB_AO_NM", "NAT_Bedford", "NAT_BedfordBase", "NAT_BE_Rock_9", "NAT_BedfordBase", "cbbeb675f834acadfab4cc6deb79ee09", 6629,
                "1240d7d315a3c64a852398657d1f6fe1", 1607, "VertexShader+PixelShader", "StaticVertexShader", "SkinnedVertexShader", "SharedPixelShader", 4,
                new[] { "nat_be_rock_9Ao", "Nat_Rocks_Granite_MS_clr", "Nat_Rocks_Granite_clr", "Nat_Rocks_Granite_Nm" },
                new[] { "ambient_occlusion_map", "diffuse_map_2", "diffuse_texture", "normal_map" },
                new[] { "s0", "usr_sampler_ambient_occlusion_map", "s1", "usr_sampler_diffuse_map_2", "s2", "usr_sampler_diffuse_texture", "s3", "usr_sampler_normal_map",
                        "s12", "samplerVolumeShadowMap", "s13", "samplerAmbientDirectionalLightColorRef", "s15", "samplerDynamicShadowMap" });

        /// lib_index()['templates'][T] (or LampGlowTemplate, VertexBlendTemplate); null when there is no such template.
        public static UxLibTemplate LibTemplate(string template)
        {
            foreach (var t in LibTemplates) if (t.name == template) return t;
            return template == LampGlowTemplate.name ? LampGlowTemplate : template == VertexBlendTemplate.name ? VertexBlendTemplate : null;
        }
        static UxLibTemplate NeedTemplate(string template) => LibTemplate(template) ?? throw new UxException("no reflex-lib template " + template);

        /// lib_shader_bytes(template): the stock .shader asset (D3D9 container) of a material template, e.g. 'Template_Prelit'.
        public byte[] LibShaderBytes(string template)
        {
            var t = NeedTemplate(template);
            return Cached("reflex-lib/shaders/" + t.name + ".shader", t.shaderMd5, "stock shader " + t.name + " (" + t.sourceSet + ")",
                () => ReadStock(t.sourceSet, t.name, "shader"));
        }
        /// lib_material_bytes(template): the stock exemplar .material (BXML) of a material template.
        public byte[] LibMaterialBytes(string template)
        {
            var t = NeedTemplate(template);
            return Cached("reflex-lib/materials/" + t.name + ".material", t.exemplarMd5, "stock material " + t.exemplar + " (" + t.sourceSet + ")", () =>
            {
                var ts = library.OpenLevel(t.sourceSet);
                foreach (var a in ts.assets) if (a.type == "material" && a.name == t.exemplar && a.PackageName == t.exemplarPackage) return ts.ReadLogical(a);
                return ReadStock(t.sourceSet, t.exemplar, "material");
            });
        }
        /// The file bytes of prototypes/<rsdata>.bxml of the reflex-lib.
        public byte[] LibPrototypeBytes(string rsdata)
        {
            var p = Proto(LibPrototypes, rsdata) ?? throw new UxException("no reflex-lib prototype " + rsdata);
            return PrototypeBytes(p, "reflex-lib");
        }
        /// lib_prototype(rsdata): (Entity Elem, (version, unknown)) of the one stock Entity of the RSData type. A fresh tree each call.
        public (UxElem entity, long version, long unknown) LibPrototype(string rsdata) => PrototypeElem(LibPrototypeBytes(rsdata), "prototypes/" + rsdata + ".bxml");

        // ------------------------------------------------------------------------------------------ the clone base (ux_base)
        public const string DEFAULT_STOCK_LEVEL = "SX_FortDodge";
        public const long BASE_SYNTH_ID = 18000001;
        /// STOCK_PINS[level][kind]: the md5 of the stock level's four files (null when the level has no pins). SX_FortDodge: the stadiums' and
        /// arenas' base; NAT_Bedford: the nationals' base (DESIGN 24).
        public static string StockPin(string level, string kind)
        {
            if (level == "SX_FortDodge")
                switch (kind)
                {
                    case "database": return "55d308da8969d938b83838ff8893cb61";
                    case "level": return "139f1a73845221cfe40c924499add011";
                    case "package": return "ed0caf84e0df49fa3f810117bc3901ae";
                    case "scene": return "d09209839b511b7c6387018eb722e7d3";
                }
            if (level == "NAT_Bedford")
                switch (kind)
                {
                    case "database": return "1535ac4b75f5d6486aec1a357d597fca";
                    case "level": return "522648f90be0be337170c3202bf134d4";
                    case "package": return "75dc4e038ee655e747b95944855bc189";
                    case "scene": return "5573223cd914b4c2bf9177746e9f3b4d";
                }
            return null;
        }
        /// One of the base's whole files: 'database', 'level' or 'scene' (md5 checked against STOCK_PINS, as ensure_stock_copy). The
        /// package is not read whole: BaseSet gives its assets.
        public byte[] BaseFile(string kind, string level = DEFAULT_STOCK_LEVEL)
        {
            UxBin.Require(kind == "database" || kind == "level" || kind == "scene", "BaseFile: " + kind);
            string pin = StockPin(level, kind) ?? throw new UxException("no md5 pins for stock level " + level);
            return Cached("base/" + level + ".dx9." + kind, pin, "stock level file " + level + ".dx9." + kind, () => library.HasLevel(level) ? library.ReadLevelFile(level, kind) : null);
        }
        /// pkg.TrackSet of the base (templates/stock-<level>/): assets by (name, type), logical bytes on demand. In an extracted library
        /// (the client's game files) the stored blobs do not exist; UxTrackSet.Blob then re-encodes (stored chunks).
        public UxTrackSet BaseSet(string level = DEFAULT_STOCK_LEVEL)
        {
            BaseFile("database", level);
            return library.OpenLevel(level);
        }

        // ------------------------------------------------------------------------------------------ the reference's folders
        /// Writes templates/stock-lib (assets/, prototypes/) and templates/reflex-lib (shaders/*.shader, materials/, prototypes/) as the
        /// reference holds them, into `folder` (tests; the converter itself reads through the methods above). Returns the relative paths.
        public List<string> WriteReferenceFolders(string folder)
        {
            var done = new List<string>();
            void Put(string rel, byte[] data)
            {
                string p = Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                File.WriteAllBytes(p, data); done.Add(rel);
            }
            foreach (var a in Assets) Put("stock-lib/assets/" + a.key, Get(a.name, a.type));
            foreach (var p in Prototypes) Put("stock-lib/" + p.file, PrototypeBytes(p));
            foreach (var t in LibTemplates)
            {
                Put("reflex-lib/shaders/" + t.name + ".shader", LibShaderBytes(t.name));
                Put("reflex-lib/materials/" + t.name + ".material", LibMaterialBytes(t.name));
            }
            foreach (var p in LibPrototypes) Put("reflex-lib/" + p.file, PrototypeBytes(p, "reflex-lib"));
            return done;
        }
    }
}
