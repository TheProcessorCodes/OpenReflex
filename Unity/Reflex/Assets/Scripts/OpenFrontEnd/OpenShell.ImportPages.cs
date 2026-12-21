// The GAME LIBRARY's and its importers' pages take the whole screen (w-importfull): what they share.
//   FullPage      the panel over the whole screen with its orange title bar (the class ou-full; OuRestyle.uss)
//   FullColumns   two columns under the title: a narrow one that says what to choose and shows what is chosen, a wide one for the browser
//   FullCentre    one centred column (a running scan or import: its step, bars and CANCEL)
//   FolderPane    the folder / file browser of every importer and of the game folder pages, as a file dialog: the path field over the
//                 drives and places (left) and the open folder's folders and files (right). A gamepad works: choosing a folder opens
//                 it and the focus goes to its first entry. What a page marks, lists and adds is its own (FolderPane's fields).
//   ChosenRow     a source that was added, with REMOVE
//   LibraryTile   a game of the library's list: one compact row (its name and platform, what it brings, what of it is installed as
//                 counts only, one button), so the list takes more games without growing much
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Reflex.Port.Content;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// A full-screen page: the panel and its title bar. The caller has called Clear.
        VisualElement FullPage(string name, string title, string classes = null)
        {
            var box = OuUi.Div("mxa-panel mxa-install ou-full" + (classes != null ? " " + classes : ""), _layer);
            box.name = name;
            OuUi.Text(title, "mxa-screen-title", box);
            return box;
        }

        /// The two columns of a full-screen page (add the button row to the box after this).
        static void FullColumns(VisualElement box, out VisualElement side, out VisualElement main)
        {
            var cols = OuUi.Div("ou-imp-cols", box);
            side = OuUi.Div("ou-imp-side", cols);
            main = OuUi.Div("ou-imp-main", cols);
        }

        /// The centred column of a full-screen page.
        static VisualElement FullCentre(VisualElement box) => OuUi.Div("ou-imp-centre", box);

        /// The list of what was found / imported on a full-screen page: its rows two abreast (the headings and notes across), scrolling down only.
        static void ImportGrid(ScrollView scroll)
        {
            scroll.contentContainer.AddToClassList("ou-imp-grid");
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        }

        /// A sentence of a full-screen page's side column.
        static Label SideText(string text, VisualElement side, string cls = "mxa-install-text")
        {
            var l = OuUi.Text(text, cls, side); l.style.whiteSpace = WhiteSpace.Normal; l.enableRichText = false;
            return l;
        }

        /// The folder / file browser of a full-screen page.
        sealed class FolderPane
        {
            /// The folder shown.
            public string dir;
            public TextField field;
            public VisualElement places, list;
            /// Shows a folder (the focus, when it was in the browser, goes to the folder's first entry).
            public Action<string> Open;
            /// Shows the open folder again (drives came or went): the focus stays on the entry it was on.
            public Action Reload;
            /// What is written after a folder's name ("✓ UNTAMED"); null: nothing, a plain folder.
            public Func<string, string> folderMark;
            /// Choosing a marked folder adds it (else it is opened).
            public Func<string, bool> folderAdds;
            /// The files listed (chosen: added); null: folders only.
            public Func<string, bool> fileShown;
            /// A file chosen, or a folder that adds.
            public Action<string> add;
            /// After a folder is shown.
            public Action<string> opened;
            /// A typed path that can't be opened: why.
            public Action<string> error;
            /// The places also list the Reflex installs found, and mark them.
            public bool installs;
            /// A typed file stands for its folder (ResolveTypedFolder); else it is added.
            public bool typedFileIsFolder;
            /// What an open folder with nothing to list says.
            public string empty = "No folders in here.";
            /// The entry the focus starts on: the first marked one (the game, a disc image), else the folder's first.
            public VisualElement First => list.Query<VisualElement>(className: "mxa-item").ToList().Find(e => e.ClassListContains("mxa-ok")) ?? OuUi.FirstItem(list);
        }

        /// Builds the browser into main and shows start.
        FolderPane BuildFolderPane(VisualElement main, string fieldName, string start, FolderPane p)
        {
            p.field = new TextField { value = start }; p.field.name = fieldName; p.field.AddToClassList("mxa-path"); main.Add(p.field);
            var cols = OuUi.Div("ou-imp-browser", main);
            var pv = new ScrollView(ScrollViewMode.Vertical); pv.AddToClassList("mxa-dir-list"); pv.AddToClassList("ou-imp-places"); cols.Add(pv);
            var fv = new ScrollView(ScrollViewMode.Vertical); fv.AddToClassList("mxa-dir-list"); fv.AddToClassList("ou-imp-folder"); cols.Add(fv);
            p.places = pv.contentContainer; p.list = fv.contentContainer;

            void Show(string dir, bool reload)
            {
                // the focus: kept in the browser when it was there (the entry of the same name on a reload, else the folder's first)
                var focused = _nav.Focused;
                bool inPlaces = focused != null && p.places.Contains(focused), inList = focused != null && p.list.Contains(focused);
                string was = (focused as Label)?.text;
                p.dir = dir; p.field.SetValueWithoutNotify(dir);
                p.places.Clear();
                OuUi.Text("DRIVES & PLACES", "mxa-dir-header", p.places);
                foreach (var (path, label) in InstallPlaces(p.installs))
                {
                    var pp = path;
                    var it = OuUi.Item(OuUi.Text(label + (p.installs && ReflexInstall.IsInstall(pp) ? "   ✓" : ""), "mxa-dir", p.places), () => p.Open(pp));
                    it.EnableInClassList("mxa-dir-current", ReflexPaths.SamePath(pp, dir));
                }
                p.list.Clear();
                if (!reload) fv.scrollOffset = Vector2.zero;
                OuUi.Text("IN " + ShortPath(dir).ToUpperInvariant(), "mxa-dir-header", p.list);
                string parent = ReflexPaths.Parent(dir);
                if (parent != null) OuUi.Item(OuUi.Text("←  ..", "mxa-dir", p.list), () => p.Open(parent));
                int shown = 0;
                try
                {
                    foreach (var d in Directory.GetDirectories(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        string name = Path.GetFileName(d);
                        if (name.StartsWith(".") || ReflexMods.IsJunk(name)) continue;
                        var dd = d; string mark = p.folderMark?.Invoke(d);
                        bool adds = mark != null && p.add != null && p.folderAdds != null && p.folderAdds(d);
                        var it = OuUi.Item(OuUi.Text((adds ? "+  " : "") + name + (mark != null ? "   " + mark : ""), "mxa-dir", p.list), () => { if (adds) p.add(dd); else p.Open(dd); });
                        it.EnableInClassList("mxa-ok", mark != null);
                        shown++;
                    }
                    int files = 0;
                    if (p.fileShown != null && p.add != null)
                        foreach (var f in Directory.GetFiles(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                        {
                            if (files >= 200) break;
                            string name = Path.GetFileName(f);
                            if (name.StartsWith(".") || !p.fileShown(f)) continue;
                            files++; shown++;
                            var ff = f;
                            var it = OuUi.Item(OuUi.Text("+  " + name + "   " + OpenWorldCache.SizeText(new FileInfo(f).Length), "mxa-dir", p.list), () => p.add(ff));
                            it.EnableInClassList("mxa-ok", true);
                        }
                    if (shown == 0) OuUi.Text(p.empty, "mxa-note", p.list).style.whiteSpace = WhiteSpace.Normal;
                }
                catch (Exception e) { OuUi.Text("This folder can't be read: " + e.Message, "mxa-error", p.list).style.whiteSpace = WhiteSpace.Normal; }
                p.opened?.Invoke(dir);
                if (inPlaces || inList)
                {
                    var from = inPlaces ? p.places : p.list;
                    var again = reload || inPlaces ? from.Query<Label>(className: "mxa-item").ToList().Find(l => l.text == was) : null;
                    var to = again ?? p.First ?? OuUi.FirstItem(p.places);
                    if (to != null) _nav.Focus(to);
                }
            }
            p.Open = d => Show(d, false);
            p.Reload = () => Show(p.dir, true);

            p.field.isDelayed = true;
            p.field.RegisterValueChangedCallback(e =>
            {
                string why;
                if (p.typedFileIsFolder || p.add == null)
                {   // a folder; a pasted file stands for its folder
                    string target = ResolveTypedFolder(e.newValue, out why);
                    if (target != null) { p.Open(target); return; }
                }
                else
                {   // any drive letter, a network path, a disc image anywhere; clear sentences for what is not a path or not there
                    string s = CleanPath(e.newValue); why = ReflexPaths.Validate(s, ReflexInstall.WindowsHost);
                    try
                    {
                        int look = 0; bool timedOut = false;
                        if (why == null) look = ReflexFs.Within(3000, () => File.Exists(s) ? 2 : Directory.Exists(s) ? 1 : 0, out timedOut);
                        if (why != null) { }
                        else if (timedOut) why = "That location did not answer (a network drive that is offline?): " + s;
                        else if (look == 2) { p.Open(Path.GetDirectoryName(Path.GetFullPath(s))); p.add(s); return; }
                        else if (look == 1) { p.Open(Path.GetFullPath(s)); return; }
                        else why = ReflexPaths.NotFound(s, PeekRoots());
                    }
                    catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is NotSupportedException || ex is UnauthorizedAccessException) { why = "That path can't be opened: " + ex.Message; }
                }
                p.field.SetValueWithoutNotify(p.dir);
                p.error?.Invoke(why);
            });
            p.Open(start);
            return p;
        }

        /// A source that was added: its name, where it is, REMOVE.
        static VisualElement ChosenRow(VisualElement parent, string title, string detail, string removeName, Action remove)
        {
            var row = OuUi.Div("ou-cache-row ou-imp-chosen", parent);
            var c = OuUi.Div("ou-cache-copy", row);
            var t = OuUi.Text("✓  " + title, "mxa-track-name ou-cache-name", c); t.enableRichText = false;
            if (!string.IsNullOrEmpty(detail)) { var d = OuUi.Text(detail, "ou-card-sub ou-cache-sub", c); d.style.whiteSpace = WhiteSpace.Normal; d.enableRichText = false; }
            if (remove != null) { var b = OuUi.Button("REMOVE", "ou-chip", remove, row); if (removeName != null) b.name = removeName; }
            return row;
        }

        /// A game of the library's list (one row). have: what of it is installed, as counts ("72 TRACKS"); none: nothing yet.
        static VisualElement LibraryTile(VisualElement grid, string platform, string title, string what, string problem, IReadOnlyList<string> have, string stateName,
                                         string buttonText, string buttonName, Action action, bool enabled, out VisualElement copy)
        {
            var card = OuUi.Div("mxa-library-card ou-lib-row", grid);
            var name = OuUi.Div("ou-lib-name", card);
            OuUi.Text(title, "mxa-track-title", name);
            OuUi.Text(platform, "mxa-library-platform", name).style.whiteSpace = WhiteSpace.Normal;
            copy = OuUi.Div("mxa-library-copy", card);
            OuUi.Text(problem ?? what, problem != null ? "mxa-error" : "mxa-library-description", copy).style.whiteSpace = WhiteSpace.Normal;
            var state = OuUi.Text(have.Count > 0 ? "✓  INSTALLED  ·  " + string.Join("  ·  ", have) : "NOT IMPORTED YET", "mxa-library-state", copy);
            state.style.whiteSpace = WhiteSpace.Normal; state.EnableInClassList("ou-lib-have", have.Count > 0);
            if (stateName != null) state.name = stateName;
            var b = OuUi.Button(buttonText, "mxa-secondary mxa-library-action", action, card);
            b.name = buttonName;
            b.SetEnabled(enabled);
            return card;
        }
    }
}
