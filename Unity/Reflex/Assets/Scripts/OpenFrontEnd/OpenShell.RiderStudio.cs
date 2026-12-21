// The garage's RIDER and VEHICLE branches as a page of their own over the whole screen (GARAGE > RIDER and everything under it: NAME &
// NUMBER, RIDER PRESETS, the gear types, their product lines and items; GARAGE > VEHICLE: MY RIDES, the vehicle list, the part types, their
// lines and items, VEHICLE TUNING, BIKE PRESETS). The drill-down of OpenShell.Garage.cs / OpenShell.GaragePages.cs is the same (the same
// levels, rows, names and test hooks); only the frame differs:
//   - the level's title on an orange bar across the top, the way down and the VEHICLE / RIDER switch under it;
//   - the level's entries on the left over the page's width, two or three abreast where they are plain cards (the gear types, the
//     product lines, the colours / styles, the nations), in one column where a row takes left / right itself (NAME & NUMBER, a colour);
//   - the rider on the right, alone: no vehicle, no compound. He is a picture of his own (FeGarage's picture mode, as the MOTOCARD
//     portrait is: OpenRiderPortrait.cs) on a plain page that covers the menu world. Drag / the right stick turns him, the wheel / the
//     triggers zoom; a gear type's levels frame the part of him the gear is worn on. The VEHICLE branch: the vehicle alone (no rider) in
//     a wider view, its card under it with its bars, a part type's levels framing the part of it. NAME & NUMBER and everything under it show his back,
//     held there (his name and number are on it) until the player goes back out of it. AUTO TURN (the box at the view's top right, R3)
//     stops the turntable; the client save keeps it (Garage.AutoTurn).
// The garage's home and PRO RIDERS keep the garage's frame over the menu world. Going from one frame to another (the home, RIDER,
// VEHICLE) builds the garage's page again on the same levels (GarageReframe).
using System;
using System.Linq;
using Reflex.Port.Content;
using Reflex.Port.FrontEnd;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// The frame on show is the rider's full-screen page.
        bool garageStudio;
        GKind garageStudioBranch = GKind.Home;   // the branch the page on show is for (Rider, Vehicle)
        VisualElement garageStudioCard;   // the card of the piece of gear in view, under the rider (hidden with none in view)
        Image garageStudioImage;
        VisualElement garageStudioSpin;   // AUTO TURN
        /// The branch whose full-screen page the levels on the way down are shown on (Home: none, the garage's frame over the menu world).
        GKind GarageStudioWantedBranch => garageStack.Count > 1 && (garageStack[1].kind == GKind.Rider || garageStack[1].kind == GKind.Vehicle) ? garageStack[1].kind : GKind.Home;
        bool GarageStudioWanted => GarageStudioWantedBranch != GKind.Home;
        /// The page on show is the vehicle's (the vehicle alone).
        bool GarageStudioVehicle => garageStudio && garageStudioBranch == GKind.Vehicle;
        /// Tests: the rider's / the vehicle's full-screen page is on show.
        public bool GarageRiderStudio => garageBuilt && garageStudio && garageStudioBranch == GKind.Rider;
        public bool GarageVehicleStudio => garageBuilt && GarageStudioVehicle;
        /// NAME & NUMBER (and the levels under it) is open: the rider shows his back, and it stays turned to the camera.
        bool GarageStudioBackView => garageStudio && !GarageStudioVehicle && garageStack.Any(l => l.kind == GKind.Identity);
        /// Tests: the turn the rider's picture is held at (null: it turns).
        public bool GarageStudioTurnLocked => garageStage != null && garageStage.turnLocked;

        public const string GarageAutoTurnKey = "Garage.AutoTurn";
        /// The rider's turntable turns by itself while the view is left alone (AUTO TURN; the client save keeps it).
        public static bool GarageAutoTurn
        {
            get => Reflex.Port.Options.ReflexSave.GetInt(GarageAutoTurnKey, 1) != 0;
            set { Reflex.Port.Options.ReflexSave.SetInt(GarageAutoTurnKey, value ? 1 : 0); Reflex.Port.Options.ReflexSave.Save(); }
        }

        /// The rider's key light (the menu world's spot aims at its own hero, far from this picture): gain, rim gain, where it hangs from
        /// the point in view in the camera's axes (right, up, towards the camera; feet), the cone's outer / inner half angles (degrees).
        public static float StudioKeyGain = 1.55f, StudioRimGain = 0.7f, StudioKeyOuter = 46f, StudioKeyInner = 24f;
        public static Vector3 StudioKeyOffset = new Vector3(6.5f, 7f, -13f);
        /// How close the rider stands in his view (OpenGarageStage.fitScale / detailFitScale: the view is tall and narrow).
        public static float StudioFit = 0.6f, StudioDetailFit = 1.6f;
        /// The same for the vehicle (a wider view).
        public static float StudioVehicleFit = 1.1f, StudioVehicleDetailFit = 1.25f, StudioVehicleLift = 0.16f;
        /// Where the rider stands in his view (OpenGarageStage.lift: above the middle, the card of the gear in view lies over the view's foot),
        /// and how many texture pixels a screen pixel of his picture gets (the picture has no anti-aliasing of its own).
        public static float StudioLift = 0.11f, StudioSharp = 1.5f;

        /// Another frame is wanted (the levels went into or out of the RIDER / VEHICLE branch): the garage's page again, on the same levels.
        void GarageReframe() => OpenGarage();

        /// The levels whose entries are plain cards: laid out abreast (the rest: one column, their rows take left / right themselves).
        static bool GarageStudioGrid(GKind kind) => kind == GKind.Rider || kind == GKind.GearSection || kind == GKind.GearLine || kind == GKind.Nation
            || kind == GKind.Vehicle || kind == GKind.Classes || kind == GKind.Models || kind == GKind.PartSection || kind == GKind.PartLine;
        /// Short cards (a colour / style, a nation): three abreast on a wide screen.
        static bool GarageStudioDense(GKind kind) => kind == GKind.GearLine || kind == GKind.Nation || kind == GKind.PartLine;

        /// The level's layout on the full-screen page (after its rows were built, and when the list's width changes).
        void GarageStudioLayout()
        {
            if (!garageStudio || garageRows == null || garageScroll == null || GTop == null) return;
            float w = garageScroll.resolvedStyle.width;
            bool known = !float.IsNaN(w) && w > 32f;
            // (a vehicle's card holds its pills beside its name: two abreast need more room than a gear card)
            bool grid = GarageStudioGrid(GTop.kind) && (!known || w >= (GTop.kind == GKind.Models ? 960f : 760f));
            bool three = grid && GarageStudioDense(GTop.kind) && known && w >= 1120f;
            garageRows.EnableInClassList("ou-rs-grid", grid);
            garageRows.EnableInClassList("ou-rs-cols3", three);
            garageScroll.EnableInClassList("ou-rs-single", !grid);
            GarageStudioSpinShown();
        }

        void BuildRiderStudioFrame()
        {
            garageStudioBranch = GarageStudioWantedBranch;
            bool vehicle = garageStudioBranch == GKind.Vehicle;
            var page = OuUi.Div("ou-garage ou-rs" + (vehicle ? " ou-rs-vehicle" : ""), _layer); page.name = "garage";

            // the level's name across the top (a level may put a button on its right end)
            var bar = garageTitleBar = OuUi.Div("ou-rs-title", page);
            garageTitle = OuUi.Text("", "ou-rs-title-text", bar); garageTitle.name = "garage-title"; garageTitle.enableRichText = false;
            // who is on the page, at the bar's right end: the number, the name, the credits
            garageIdBlock = OuUi.Div("ou-rs-who", bar); garageIdBlock.pickingMode = PickingMode.Ignore;
            garageNumber = OuUi.Text("", "ou-rs-who-number", garageIdBlock); garageNumber.enableRichText = false;
            garageName = OuUi.Text("", "ou-rs-who-name", garageIdBlock); garageName.enableRichText = false;
            garageCredits = OuUi.Text("", "ou-pill ou-pill-gold ou-stage-credits", garageIdBlock);

            var cols = OuUi.Div("ou-rs-cols", page);
            var menu = OuUi.Div("ou-rs-menu", cols); menu.name = "garage-panel";

            // the head: BACK and the way down on the left, the VEHICLE / RIDER switch on the right, what the level asks for under them
            garageHead = OuUi.Div("ou-ghead ou-rs-head", menu); garageHead.name = "garage-head";
            var crumbRow = OuUi.Div("ou-gcrumb-row", garageHead);
            var up = OuUi.Div("ou-gup", crumbRow); up.name = "garage-up";
            OuUi.Text("‹", "ou-gup-arrow", up); OuUi.Text("BACK", "ou-gup-label", up);
            up.pickingMode = PickingMode.Position;
            up.RegisterCallback<ClickEvent>(e => { if (e.button != 0) return; OuSound.Play("Back"); GarageBack(); });
            garageCrumb = OuUi.Text("", "ou-gcrumb", crumbRow); garageCrumb.name = "garage-crumb"; garageCrumb.enableRichText = false;
            OuUi.Div("ou-spacer", crumbRow);
            var tabs = OuUi.Div("ou-gtabs ou-gbranch ou-rs-tabs", crumbRow);
            var tabsKey = OuUi.Div("ou-gbranch-key", tabs); tabsKey.name = "garage-tabs-key"; tabsKey.pickingMode = PickingMode.Ignore;
            OuUi.Hints(tabsKey, (OuUi.KeyTabs, ""));
            foreach (var (label, name, kind) in new[] { ("VEHICLE", "garage-tab-2", GKind.Vehicle), (OpenContent.Str("STR_GARAGE_RIDER", "RIDER").ToUpperInvariant(), "garage-tab-0", GKind.Rider) })
            {
                var k = kind;
                var t = OuUi.Div("mxa-button ou-gtab", tabs); t.name = name;
                OuUi.Text(label, "mxa-button-label", t); OuUi.Div("ou-gtab-bar", t);
                t.pickingMode = PickingMode.Position;
                t.RegisterCallback<ClickEvent>(e => { if (e.button != 0) return; OuSound.Play("LeftRight"); GarageGoBranch(k); });
            }
            garageLevelSub = OuUi.Text("", "ou-glevel-sub", garageHead); garageLevelSub.name = "garage-level-sub"; garageLevelSub.enableRichText = false;

            garageScroll = new ScrollView { name = "garage-rows" };
            garageScroll.AddToClassList("ou-garage-rows"); garageScroll.AddToClassList("mxa-option-rows"); garageScroll.AddToClassList("ou-rs-rows");
            garageScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden; garageScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            menu.Add(garageScroll);
            garageRows = garageScroll.contentContainer;
            garageScroll.RegisterCallback<PointerUpEvent>(e => { if (e.button == 1 && garageDialog == null && osk == null) { OuSound.Play("Back"); GarageBack(); } });
            garageScroll.RegisterCallback<GeometryChangedEvent>(_ => GarageStudioLayout());

            var foot = OuUi.Div("ou-rs-foot", menu);
            garageStatus = OuUi.Text("CHANGES SAVE AUTOMATICALLY", "mxa-note ou-garage-status", foot);
            var actions = OuUi.Div("ou-garage-actions", foot); actions.name = "garage-actions";
            var ride = OuUi.Button("TEST RIDE", "mxa-start ou-cta ou-garage-ride", () => GarageTestRide(), actions); ride.name = "garage-test-ride";
            var done = OuUi.Button("DONE", "mxa-start ou-cta", ShowMain, actions); done.name = "garage-back";
            OuTheme.Backdrop(done);
            OuWidgets.LinkRow(new[] { ride, done });

            // the rider (the vehicle), alone
            var stage = OuUi.Div("ou-rs-stage", cols); stage.name = "garage-stage";
            var glow = OuUi.Div("ou-stage-glow ou-rs-glow", stage); glow.style.backgroundImage = OpenGarageStage.Glow; glow.pickingMode = PickingMode.Ignore;
            garageView = OuUi.Div("ou-rs-view", stage); garageView.name = "stage-view";
            garageView.pickingMode = PickingMode.Position;
            try
            {
                // a place of its own: the MOTOCARD portrait's rider stands at FeGarage's default place on the same layer (OpenRiderPortrait),
                // the trick preview's at 3000 (OpenStuntPreview), and this camera would draw them beside the rider
                garagePreview = new FeGarage(transform, new Vector3(6000f, -20000f, 0f), null, FeGarage.Layer) { stageFloor = true, floorMargin = 0.35f };
                garagePreview.camera.enabled = false;   // (drawn by hand every frame, under the rider's own key light: GarageStudioDraw)
                // the camera turns about the rider: its travel is not speed (and the blur's pass would make the picture's background opaque)
                var blur = garagePreview.camera.GetComponent<Reflex.Port.Rendering.ReflexSpeedBlur>(); if (blur) blur.enabled = false;
                MenuWorld?.ReapplyGlobals();            // (FeGarage's picture mode set the garage's lighting: the compound's own goes back)
                garageStage = vehicle ? new OpenGarageStage(garagePreview) { fitScale = StudioVehicleFit, detailFitScale = StudioVehicleDetailFit, lift = StudioVehicleLift }
                                      : new OpenGarageStage(garagePreview) { fitScale = StudioFit, detailFitScale = StudioDetailFit, lift = StudioLift };
                garageStudioImage = new Image { name = "garage-preview", scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore, image = garagePreview.Texture };
                garageStudioImage.AddToClassList("ou-garage-image"); garageView.Add(garageStudioImage);
                // (a picture camera's texture comes out top to bottom on some Metal set-ups: the portrait found out for this run, OpenRiderPortrait.Mirrored)
                if (_portrait != null && _portrait.TurnedOver > 0) garageStudioImage.style.scale = new Scale(new Vector3(1f, -1f, 1f));
                garageView.RegisterCallback<GeometryChangedEvent>(_ => GarageFitTexture());
                HookStageMouse(garageView);
            }
            catch (Exception e) { garageStatus.text = "Preview unavailable: " + e.Message; Debug.LogWarning("[Garage] " + e); garagePreview?.Destroy(); garagePreview = null; garageStage = null; }

            // across the view's top: what the mouse does on the left, AUTO TURN on the right
            var top = OuUi.Div("ou-rs-top", stage); top.pickingMode = PickingMode.Ignore;
            garageHint = OuUi.Text("", "ou-rs-hint", top); garageHint.pickingMode = PickingMode.Ignore;
            garageStudioSpin = OuUi.Div("ou-rs-spin", top); garageStudioSpin.name = "garage-auto-turn";
            garageStudioSpin.pickingMode = PickingMode.Position;
            var box = OuUi.Div("ou-rs-spin-box", garageStudioSpin); box.pickingMode = PickingMode.Ignore;
            OuUi.Text("✓", "ou-rs-spin-check", box).pickingMode = PickingMode.Ignore;
            OuUi.Text("AUTO TURN", "ou-rs-spin-label", garageStudioSpin).pickingMode = PickingMode.Ignore;
            var pad = OuUi.Div("ou-rs-spin-key", garageStudioSpin); pad.pickingMode = PickingMode.Ignore;
            garageStudioSpin.RegisterCallback<ClickEvent>(e => { if (e.button != 0) return; GarageStudioToggleAutoTurn(); e.StopPropagation(); });
            GarageStudioSpinShown();
            garageSub = new Label();   // (what the rider wears: the entries beside him say it; kept for the garage's shared code)

            // what is in view: the piece of gear (its line, its name, EQUIPPED / PREVIEW, its price)
            var bottom = OuUi.Div("ou-rs-bottom", stage); bottom.pickingMode = PickingMode.Ignore;
            garageStageNote = new Label { name = "garage-stage-note", enableRichText = false, pickingMode = PickingMode.Ignore };
            garageStageNote.AddToClassList("ou-gstage-note"); garageStageNote.style.display = DisplayStyle.None;
            bottom.Add(garageStageNote);
            garageStudioCard = OuUi.Div("ou-rs-card", bottom); garageStudioCard.style.display = DisplayStyle.None;
            garageMake = OuUi.Text("", "ou-stage-make", garageStudioCard);
            garageModelName = OuUi.Text("", "ou-stage-model-name", garageStudioCard);
            garageBadges = OuUi.Div("ou-stage-badges", garageStudioCard);
            garageStats = OuUi.Div("ou-gstats ou-rs-stats", garageStudioCard);   // (the vehicle's bars; the rider's page has none)
            if (!vehicle) garageStats.style.display = DisplayStyle.None;
            GarageHints();
        }

        /// AUTO TURN on / off (the box, R3).
        public void GarageStudioToggleAutoTurn()
        {
            GarageAutoTurn = !GarageAutoTurn;
            OuSound.Play("LeftRight");
            GarageStudioSpinShown();
        }

        /// The box as AUTO TURN is (dimmed while the back view holds the turn anyway), and the pad's key for it.
        void GarageStudioSpinShown()
        {
            if (garageStudioSpin == null) return;
            garageStudioSpin.EnableInClassList("ou-rs-spin-on", GarageAutoTurn);
            garageStudioSpin.EnableInClassList("ou-rs-spin-held", GarageStudioBackView);
            var key = garageStudioSpin.Q<VisualElement>(className: "ou-rs-spin-key");
            if (key != null) { key.Clear(); if (OuMenuInput.GamepadLast) OuUi.Hints(key, ("R3", "")); }
            if (garageHint != null) garageHint.text = GarageStudioBackView ? "BACK VIEW  ·  WHEEL TO ZOOM" : "DRAG TO TURN  ·  WHEEL TO ZOOM";
        }

        /// The rider's turntable this frame: R3 switches AUTO TURN, the back view holds the turn.
        void GarageStudioTick(bool typing)
        {
            if (!garageStudio || garageStage == null) return;
            if (!typing && garageDialog == null && osk == null && OuDevice.LastPad is UnityEngine.InputSystem.Gamepad g && g.rightStickButton.wasPressedThisFrame)
                GarageStudioToggleAutoTurn();
            bool held = GarageStudioBackView;
            garageStage.turnLocked = held;
            garageStage.autoTurn &= GarageAutoTurn;
            if (garageStudioSpin != null && garageStudioSpin.ClassListContains("ou-rs-spin-held") != held) GarageStudioSpinShown();
        }

        /// The card under the rider: shown with a piece of gear (or a product line) in view.
        void GarageStudioCardShown(bool on)
        {
            if (garageStudioCard != null) garageStudioCard.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// The rider alone, whatever a level asks to be shown: no vehicle, and a vehicle's shots are the rider's. On the vehicle's page the
        /// vehicle alone: no rider, the rider's shots are the vehicle's.
        void GarageStudioSubject(ref Func<(BikeSpec bike, RiderSpec rider, bool beside)> make, ref OpenGarageStage.Shot shot)
        {
            var inner = make;
            if (GarageStudioVehicle)
            {
                make = () =>
                {
                    var (b, _, _) = inner();
                    b ??= EquippedHero().bike;
                    return (b, null, false);
                };
                switch (shot)
                {
                    case OpenGarageStage.Shot.Vehicle: case OpenGarageStage.Shot.Front: case OpenGarageStage.Shot.Rear: case OpenGarageStage.Shot.Wheels:
                    case OpenGarageStage.Shot.Low: break;
                    default: shot = OpenGarageStage.Shot.Vehicle; break;
                }
                return;
            }
            make = () =>
            {
                var (_, r, _) = inner();
                r ??= EquippedHero().rider;
                return (null, r, false);
            };
            switch (shot)
            {
                case OpenGarageStage.Shot.Rider: case OpenGarageStage.Shot.Head: case OpenGarageStage.Shot.Torso: case OpenGarageStage.Shot.Legs:
                case OpenGarageStage.Shot.Feet: case OpenGarageStage.Shot.Hands: case OpenGarageStage.Shot.Back: break;
                default: shot = OpenGarageStage.Shot.Rider; break;
            }
            if (GarageStudioBackView) shot = OpenGarageStage.Shot.Back;   // (NAME & NUMBER: his back, whatever row is in hand)
        }

        static readonly int StudioSpotPos = Shader.PropertyToID("_RfxMenuSpotPos"), StudioSpotDir = Shader.PropertyToID("_RfxMenuSpotDir"),
            StudioSpotCone = Shader.PropertyToID("_RfxMenuSpotCone"), StudioSpotRim = Shader.PropertyToID("_RfxMenuRimColor");

        /// The rider's picture, drawn now: the menu's key spot (Reflex/Vehicle's menu term) hung on the camera's side of him for this
        /// render and put back, so the menu world behind the page keeps its own.
        void GarageStudioDraw()
        {
            if (!garageStudio || garagePreview == null || garagePreview.world || garageStage == null || !garagePreview.Texture) return;
            var cam = garagePreview.camera; if (!cam) return;
            var p0 = Shader.GetGlobalVector(StudioSpotPos); var d0 = Shader.GetGlobalVector(StudioSpotDir);
            var c0 = Shader.GetGlobalVector(StudioSpotCone); var r0 = Shader.GetGlobalVector(StudioSpotRim);
            try
            {
                var aim = garagePreview.root.transform.position + garageStage.AimPoint;
                var spot = aim + cam.transform.rotation * StudioKeyOffset;
                var d = (aim - spot).normalized;
                Shader.SetGlobalVector(StudioSpotPos, new Vector4(spot.x, spot.y, spot.z, StudioKeyGain));
                Shader.SetGlobalVector(StudioSpotDir, new Vector4(d.x, d.y, d.z, Mathf.Cos(StudioKeyOuter * Mathf.Deg2Rad)));
                Shader.SetGlobalVector(StudioSpotCone, new Vector4(Mathf.Cos(StudioKeyInner * Mathf.Deg2Rad), 80f, 0.45f, StudioRimGain));
                Shader.SetGlobalVector(StudioSpotRim, OpenMenuWorld.SpotRimColor);
                cam.Render();
            }
            catch (Exception e) { Debug.LogWarning("[Garage] the rider's picture: " + e.Message); }
            finally
            {
                Shader.SetGlobalVector(StudioSpotPos, p0); Shader.SetGlobalVector(StudioSpotDir, d0);
                Shader.SetGlobalVector(StudioSpotCone, c0); Shader.SetGlobalVector(StudioSpotRim, r0);
            }
        }
    }
}
