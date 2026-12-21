// MX vs ATV Untamed machines: the Reflex-schema parameter file of an imported trophy truck / buggy (core/plan/UNTAMED_VEHICLES.md
// "Physics"). Unity-free (System only), like the rest of the importer.
//
// The file is Reflex's own class file (truck2WD_vehicle / buggy_vehicle) with the records below replaced. How the core's two simulations
// use the geometry records (core/game/vehicle_truck_geometry.c 004564d0, vehicle_buggy_geometry.c 004ba270, fourwheel_suspension.c,
// vehicle_fourwheel_methods.c; checked with core/tools/untamed_class_probe.c on the stock Pro 2 and Super Buggy):
//
//   * Five bodies: the chassis at its CENTRE OF MASS and four wheels (front left, front right, rear left, rear right; left is -x).
//     Every attachment record is measured from the MODEL ORIGIN (the Reflex hierarchy's OBJ_Frame, where the slot's collision proxy,
//     rider locator and cameras hang); the simulation subtracts MassProps_MainBodyCMOffset itself. Vehicle position (V+0xc0) =
//     chassis body - R * CMOffset.
//   * Front (both families): the wheel swings on an arm of FrontSuspension_AArmLength about the point AArmMainBodyAttachmentVector
//     (the file holds the left one, x < 0; the right is mirrored), in the frame's x-y plane, at the attachment's z:
//         wheel = (-(|ax| + sqrt(L^2 - (y - ay)^2) [+ FrontTires_Width, buggy only]), y, az)
//     (the buggy carries the wheel one FrontTires_Width outboard of the arm's end, about which it also steers: the Super Buggy's bodies
//     stand 8.1 ft apart). The arm falls back to a fixed direction when it would turn more than 60 degrees from level.
//   * Rear, truck: a solid axle. Its middle swings on TrailingArmLength about (0, ay, az) in the y-z plane, behind the attachment:
//         axle middle = (0, y, az - sqrt(L^2 - (y - ay)^2)), the wheels at -/+ |TrailingArmMainBodyAttachmentVector.x| along the axle
//   * Rear, buggy: two independent trailing arms: wheel = (-|ax|, y, az - sqrt(L^2 - (y - ay)^2)).
//     (Both fall back to a fixed direction past 45 degrees from level.)
//   * Springs: vertical in the frame, from the height <axle>Suspension_SpringYAttachmentPoint down to the wheel centre:
//         length = SpringY - wheel y;  force = (length - SpringRestLength) * ShockKSpring  (+ the dampers);  a hard stop at
//         length = BottomOutLength. (The garage's suspension slider scales K and the dampers by 0.9 .. 1.1.)
//     So a wheel hangs at SpringY - SpringRestLength in the air and stands higher by its spring force / K. That force is more than
//     the wheel's share of the weight: the tyre's ground contact takes about 90 % of a wheel's speed into the ground away each step
//     and moves the wheel back out by position, so a wheel standing on the ground keeps a steady downward speed (the force on it over
//     its mass times about 1/120 s), and the rebound damper turns that speed into a steady pull on the chassis (below: Slot.kcF / kcR).
//     Every stock machine stands so (the Pro 2's wheels at 3 ft/s: its springs carry about twice its weight).
//   * Not driven by the file: the chassis collision proxy (the slot's: a Pro 2's boxes reach 1.46 ft below and from -9.6 to +8.35 ft
//     along the model origin; a Super Buggy's 1.2 ft below, -6.5 .. +8.3), and the chassis' ground probes (vehicle_fourwheel_probes.c:
//     fixed points in the chassis body's frame, about the centre of mass, the lowest 2 ft below it; Pro 2 from z -10.5 to +8.5,
//     Super Buggy -8 .. +5.5).
//
// What Build chooses (every number is in the report):
//   stance      level. A stored pose whose axles' ground lines differ by more than 0.25 ft is taken as the suspension hanging (the trophy
//               truck's is nose down by 0.93 ft, its arms 27 degrees down): the machine stands a quarter of Untamed's StrutCompression
//               higher on the axle whose stored ground line is the higher one, the other axle at the same ground line. Otherwise (the
//               buggy) the stored pose is the standing one and the ground is the mean of the two lines.
//   origin      the model origin sits as high over the ground as the Reflex machine's (so the slot's proxy keeps its ground clearance)
//               and, along z, where the proxy's middle meets the body's middle (Geometry.bodyZ; without it: where the wheelbase's
//               middle sits on the Reflex machine).
//   wheels      at Untamed's track and wheelbase when standing: the front arm about Untamed's lower arm pivot (x), level at mid travel;
//               the rear arm about Untamed's swing arm pivot (truck) / a trailing arm behind the wheel (buggy: Untamed's is an A-arm).
//   travel      the standing sag (below) down (a linear spring hangs its wheel where it carries nothing), the rest of Untamed's
//               StrutCompression up, capped so that the proxy and the ground probes stay off level ground at full bump.
//   springs     each axle's rate per sprung mass the Reflex machine's x 0.75 (softer), dampers at its damping ratio; the sag follows.
//   mass        Untamed's Weight (lb / 32.2) less four wheels (Reflex's tyres scaled with radius^2 x width, or heavier where the
//               dampers need it); the buggy's Inertia as it is, the trophy truck's the Pro 2's (Untamed's rocks it at rest: Slot.rxInertia);
//               the centre of mass at CofG's z, as high over the ground as the Reflex machine's (the ground probes hang from it: Untamed's
//               CofG is lower).
//   engine      HPs / RPMs as a torque curve over rad/s (the low-rev torque capped at twice the torque at peak power), no torque 5 %
//               past Untamed's last point (the rev limit), Untamed's gear ratios and final drive with a primary reduction of 1.
//   forces      the records that are forces or torques sized for the Reflex machine's weight (brakes, side slip drag, doughnut force)
//               scaled with the weight, the brakes also with the tyre radius.
//   as Reflex's friction, the drag and downforce curves, steering, air control, clutch.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UntamedVehiclePhysics
    {
        /// The model's rest geometry, in mesh space (feet, X right, Y up, Z forward). Wheels: front left, front right, rear left, rear right.
        public sealed class Geometry
        {
            public float[][] wheelCentres;      // [4][3]
            public float[] tyreRadius;          // front, rear
            public float[] tyreWidth;           // front, rear
            public float[][] frontArmPivot;     // [2][3] left, right: the lower arm's chassis pivot
            public float[][] rearArmPivot;      // [2][3] left, right: the trailing / swing arm's chassis pivot (a buggy's rear A-arm's)
            public float[] bodyZ;               // optional [min z, max z] of the body mesh (bumper to bumper): places the slot's collision proxy along the body
        }

        public sealed class Result
        {
            public byte[] bxml;                 // the parameter file rx_session_vehicle_physics takes
            public float[] frameOrigin;         // the physics body frame's origin in mesh space (the mesh's OBJ_Frame node): the MODEL ORIGIN, from which
                                                // the file's attachment vectors are measured and at which the slot's proxy / rider locator hang
            public float[][] stand;             // [4][3] the wheel centres in the frame's space, standing on level ground
            public string report;               // what was mapped, for the import log
            public float[] cmOffset;            // the file's MassProps_MainBodyCMOffset: the centre of mass in the frame's space. The simulation's chassis
                                                // body (body 0 of rx_session_vehicle_info) is the centre of mass: frame = body 0 - R(body 0) * cmOffset
            public float groundY;               // the ground under the standing machine, in the frame's space (y)
            public float[] hang;                // [front, rear] how far below `stand` a wheel hangs in the air (ft)
            public float[] bump;                // [front, rear] how far above `stand` a wheel can come (ft)
        }

        // What the probe measured on the stock machines (core/tools/untamed_class_probe.c, 2026-12-13), per family.
        sealed class Slot
        {
            public string type;                 // the file's root type
            public double originOverGround;     // the model origin over the ground, standing
            public double wheelMidZ;            // the wheelbase's middle along the model origin's z
            public double proxyMidZ;            // the collision proxy's middle along z
            public double proxyBelow;           // how far the proxy reaches below the model origin
            public double cmOverGround;         // the centre of mass over the ground, standing (the body's ground probes hang from it)
            public double kcF, kcR;             // 1/s: the tyre contact's take on a standing wheel's speed, per wheel mass (below: the contact bias)
            public bool buggy;
            // The Reflex machine's MassProps_MainBodyInertia instead of Untamed's Inertia. The trophy truck with Untamed's 1300,6000,3500
            // never stood still in truck2WD: it entered rest, a front tyre's rolling grip flag (wheel +0xc4, truck_tyre.c) dropped within
            // 10 .. 16 steps, the leave test (bike_sim.c 00432360) took it out of rest and the next step back in, zeroing every speed: the
            // chassis rocked at 4 .. 5 Hz, 0.25 ft/s, on every track measured, whatever the dampers, tyre masses, friction or brakes. With
            // the Pro 2's 1250,1750,750 it stays in rest (0.002 .. 0.008 ft/s on SX_Springfield, NAT_Concord, SX_Kingston, PX_Laguna);
            // the Pro 2's scaled with the body mass (x 1.15) rocked again on SX_Springfield, so the value is taken as it is (the body is
            // 125 slugs against the Pro 2's 109). The buggy stands still with Untamed's and is 2.25 x the Super Buggy's mass: kept.
            public bool rxInertia;
        }
        static readonly Slot Truck = new Slot { type = "truck2WD", originOverGround = 3.320, wheelMidZ = 0.133, proxyMidZ = -0.62, proxyBelow = 1.46, cmOverGround = 3.320,
                                                kcF = 108, kcR = 90, rxInertia = true };
        static readonly Slot Buggy = new Slot { type = "buggy", originOverGround = 3.118, wheelMidZ = 1.36, proxyMidZ = 0.90, proxyBelow = 1.20, cmOverGround = 3.618,
                                                kcF = 134, kcR = 76, buggy = true };

        const double G = 32.2;                  // ft/s^2 (VehicleSim_Gravity's)
        const double Stiffness = 0.75;          // each axle's spring rate per sprung mass against the Reflex machine's: softer
        const double StandFraction = 0.25;      // of Untamed's StrutCompression the machine stands above its stored (hanging) pose
        const double WheelDamperRate = 50;      // 1/s: a wheel's rebound damper coefficient over its mass, at most
        const double DroopTell = 0.25;          // ft between the stored axles' ground lines from which the stored pose counts as hanging
        const double StandLength = 4.75;       // the spring's length when standing (the Pro 2's: only its differences to rest / bottom-out act)
        const double TorqueCap = 2.0;           // x the torque at peak power
        const double RevOver = 1.05;            // the rev limit (torque 0) over Untamed's last engine point
        const double ProxyClear = 0.15;         // the proxy stays this far off level ground at full bump
        const double ProbeDepth = 2.0;          // the body's lowest ground probes, below the centre of mass (vehicle_fourwheel_probes.c: y -2)
        const double ProbeClear = 0.05;         // ... stay this far off level ground at full bump

        /// family: "trophy" (over Reflex's truck2WD_vehicle) or "buggy" (over buggy_vehicle). reflexClassBxml: that Reflex file as stored;
        /// untamedPhysicsBxml: Untamed's TrophyTruckPhysics / BuggyPhysics as stored.
        public static Result Build(string family, byte[] reflexClassBxml, byte[] untamedPhysicsBxml, Geometry g)
        {
            Slot slot = family == "trophy" ? Truck : family == "buggy" ? Buggy : throw new UxException("UntamedVehiclePhysics: no family '" + family + "'");
            if (g == null || g.wheelCentres == null || g.wheelCentres.Length != 4 || g.tyreRadius == null || g.tyreRadius.Length != 2 || g.tyreWidth == null || g.tyreWidth.Length != 2)
                throw new UxException("UntamedVehiclePhysics: the geometry needs four wheel centres and the front / rear tyre sizes");
            var rxDoc = new UxBxml(reflexClassBxml);
            UxElem rx = rxDoc.ToTree();
            if (rx.AttrStr("type") != slot.type) throw new UxException("UntamedVehiclePhysics: the Reflex file's type is '" + rx.AttrStr("type") + "', not '" + slot.type + "'");
            UxElem ux = new UxBxml(untamedPhysicsBxml).ToTree();
            var rep = new StringBuilder();

            // ---- Untamed's values
            double weight = UxNum(ux, "Weight");
            double[] inertia = slot.rxInertia ? RxList(rx, "MassProps_MainBodyInertia", 3) : UxList(ux, "Inertia", 3), cofg = UxList(ux, "CofG", 3);
            double travelF = UxNum(ux, "FrontTire", "StrutCompression"), travelR = UxNum(ux, "RearTire", "StrutCompression");
            double finalRatio = UxNum(ux, "Engine", "FinalGearRatio"), minRpm = UxNum(ux, "Engine", "MinRPM");
            double[] gears = UxList(ux, "Engine", "GearRatios", 5), hps = UxList(ux, "Engine", "HPs", 0), rpms = UxList(ux, "Engine", "RPMs", 0);
            if (hps.Length != rpms.Length || hps.Length < 3) throw new UxException("UntamedVehiclePhysics: the engine curve has " + hps.Length + " HPs and " + rpms.Length + " RPMs");
            if (!(weight > 500 && weight < 20000) || !(travelF > 0.3 && travelF < 6) || !(travelR > 0.3 && travelR < 6)) throw new UxException("UntamedVehiclePhysics: weight / strut compression out of range");

            // ---- the model: symmetric about the wheels' middle
            double rF = g.tyreRadius[0], rR = g.tyreRadius[1], wF = g.tyreWidth[0], wR = g.tyreWidth[1];
            double midX = (g.wheelCentres[0][0] + g.wheelCentres[1][0] + g.wheelCentres[2][0] + g.wheelCentres[3][0]) / 4;
            double halfF = (g.wheelCentres[1][0] - g.wheelCentres[0][0]) / 2, halfR = (g.wheelCentres[3][0] - g.wheelCentres[2][0]) / 2;
            double yF0 = (g.wheelCentres[0][1] + g.wheelCentres[1][1]) / 2, yR0 = (g.wheelCentres[2][1] + g.wheelCentres[3][1]) / 2;
            double zF = (g.wheelCentres[0][2] + g.wheelCentres[1][2]) / 2, zR = (g.wheelCentres[2][2] + g.wheelCentres[3][2]) / 2;
            double wheelbase = zF - zR;
            if (!(halfF > 1 && halfR > 1 && wheelbase > 3 && rF > 0.5 && rR > 0.5)) throw new UxException("UntamedVehiclePhysics: the wheels are not a machine's (track " + F(2 * halfF) + " / " + F(2 * halfR) + ", wheelbase " + F(wheelbase) + ")");

            // ---- the stance (mesh space): the ground line of the standing machine, level
            double gF0 = yF0 - rF, gR0 = yR0 - rR;   // the stored pose's ground lines
            // (ground lines more than DroopTell apart: the stored pose is the suspension hanging, as the trophy truck's; otherwise it is the
            // standing machine already, as the buggy's, and the ground is the two lines' mean)
            bool hanging = Math.Abs(gF0 - gR0) > DroopTell;
            double ground = !hanging ? (gF0 + gR0) / 2 : gF0 >= gR0 ? gF0 + StandFraction * travelF : gR0 + StandFraction * travelR;
            double yF = ground + rF, yR = ground + rR;   // the standing wheel centres

            // ---- the model origin (mesh space)
            double oy = ground + slot.originOverGround;
            double oz = g.bodyZ != null && g.bodyZ.Length == 2 && g.bodyZ[1] > g.bodyZ[0] ? (g.bodyZ[0] + g.bodyZ[1]) / 2 - slot.proxyMidZ : (zF + zR) / 2 - slot.wheelMidZ;
            // (the origin stays between the axles, a fifth of the wheelbase inside each)
            oz = Math.Min(zF - 0.2 * wheelbase, Math.Max(zR + 0.2 * wheelbase, oz));
            double ox = midX;

            // ---- the masses
            double tyreMassF0 = RxNum(rx, "MassProps_FrontTireMass"), tyreMassR0 = RxNum(rx, "MassProps_RearTireMass"), body0 = RxNum(rx, "MassProps_MainBodyMass");
            double rF0 = RxNum(rx, "FrontTires_Radius"), rR0 = RxNum(rx, "RearTires_Radius"), wF0 = RxNum(rx, "FrontTires_Width"), wR0 = RxNum(rx, "RearTires_Width");
            double tyreF = tyreMassF0 * (rF * rF * wF) / (rF0 * rF0 * wF0), tyreR = tyreMassR0 * (rR * rR * wR) / (rR0 * rR0 * wR0);
            double total = weight / G, total0 = body0 + 2 * tyreMassF0 + 2 * tyreMassR0, massRatio = total / total0;
            double[] tyreInF = RxList(rx, "MassProps_FrontTireInertia", 3), tyreInR = RxList(rx, "MassProps_RearTireInertia", 3);
            // (the wheels' spin inertia goes with the tyre alone: mass x radius^2)
            double inF = tyreF / tyreMassF0 * (rF * rF) / (rF0 * rF0), inR = tyreR / tyreMassR0 * (rR * rR) / (rR0 * rR0);
            double tyreOnlyF = tyreF, tyreOnlyR = tyreR;

            // ---- the centre of mass (mesh space): CofG's z, kept so that each axle carries 30 % at least. Its height is the Reflex machine's,
            // not CofG's: the simulation's chassis-ground contact is a fixed set of probe points in the chassis body's frame (the centre of
            // mass; vehicle_fourwheel_probes.c 004bf400 / 0045b8f0), the lowest 2 ft below it. Untamed's CofG (TT 2.5 ft over its ground,
            // the buggy 1.2) puts them in the ground: the probe pushed the standing buggy up and down every quarter second (a stock Super
            // Buggy with its CMOffset 2 ft lower did the same). At the Reflex height they clear level ground by the stock machine's margin.
            double cmZ = Math.Min(zR + 0.7 * wheelbase, Math.Max(zR + 0.3 * wheelbase, cofg[2]));
            double cmH = slot.cmOverGround, uxCmH = cofg[1] - Math.Max(gF0, gR0);
            double cmY = ground + cmH;
            double[] cm = { 0, cmY - oy, cmZ - oz };   // MassProps_MainBodyCMOffset
            double shareF = (cmZ - zR) / wheelbase;

            // ---- springs, dampers, travel
            double kF0 = RxNum(rx, "FrontSuspension_ShockKSpring"), kR0 = RxNum(rx, "RearSuspension_ShockKSpring");
            // the Reflex machine's own wheel loads, from its file (the standing rear wheels sit about an arm's length behind the attachment)
            double[] a0F = RxList(rx, "FrontSuspension_AArmMainBodyAttachmentVector", 3), a0R = RxList(rx, "RearSuspension_TrailingArmMainBodyAttachmentVector", 3), cm0 = RxList(rx, "MassProps_MainBodyCMOffset", 3);
            double z0F = a0F[2], z0R = a0R[2] - RxNum(rx, "RearSuspension_TrailingArmLength"), share0 = (cm0[2] - z0R) / (z0F - z0R);
            double load0F = body0 * G * share0 / 2, load0R = body0 * G * (1 - share0) / 2;
            double rebF0 = RxNum(rx, "FrontSuspension_ShockDampDeCompression"), rebR0 = RxNum(rx, "RearSuspension_ShockDampDeCompression");
            // The wheel bodies carry the whole unsprung mass, and the simulation's dampers act on them explicitly. A guard: each wheel weighs
            // its rebound coefficient / WheelDamperRate at least, the body gives up that mass (the loads, springs and dampers follow: a few
            // rounds settle it). (Untamed's wheels are heavier than that already: the guard does not act on the four chassis. The Pro 2's
            // standing at twice the sag of its weight is the contact bias below, not this.)
            // Springs: each axle's rate per sprung mass is the Reflex machine's x Stiffness (K / m, the ride frequency squared; a softer
            // Pro 2 / Super Buggy), so K goes with the axle's load; the dampers keep the damping ratio (c ~ sqrt(K m)). The standing sag
            // follows from the spring force the wheel needs: its load L plus the contact bias. A standing wheel keeps a steady downward
            // speed b = (F + m g) / (kc m + c) (F the spring force, m the wheel mass, c the rebound coefficient; the tyre contact removes
            // kc m of it per ft/s, about 0.9 x 120 per second x m), and the rebound damper pulls the chassis down by c b. So
            //     F = L + c b  ->  F = (L (kc m + c) + c m g) / (kc m),  sag = F / K.
            // kc per axle from the instrumented core (2026-12-13, SX_Springfield, the wheels' steady speed and spring lengths at rest):
            // truck front 101 .. 119, rear 90 .. 116 (stock Pro 2 109 / 106, TT_01 108 / 90 standing in rest on four tracks); buggy front
            // 134 (stock and DB_01 alike), rear 58 .. 104 (it falls with the wheel mass: DB_01 76). Slot.kcF / kcR are the generated chassis' own. Earlier the truck
            // family was taken as biasless: its PX_Laguna start spot makes a front wheel's contact flicker, the machine re-enters rest
            // every other step, rest zeroes the wheels' speeds and so the bias (the stance there was 0.2 ft higher than elsewhere).
            double body = 0, loadF = 0, loadR = 0, kF = 0, kR = 0, dampF = 1, dampR = 1;
            for (int round = 0; round < 12; round++)
            {
                body = total - 2 * tyreF - 2 * tyreR;
                if (!(body > 0.5 * total)) throw new UxException("UntamedVehiclePhysics: the wheels weigh more than half the machine");
                loadF = body * G * shareF / 2; loadR = body * G * (1 - shareF) / 2;   // lb per wheel
                kF = kF0 * Stiffness * loadF / load0F; kR = kR0 * Stiffness * loadR / load0R;
                dampF = Math.Sqrt(kF / kF0 * loadF / load0F); dampR = Math.Sqrt(kR / kR0 * loadR / load0R);
                tyreF = Math.Max(tyreF, rebF0 * dampF / WheelDamperRate); tyreR = Math.Max(tyreR, rebR0 * dampR / WheelDamperRate);
            }
            double cF = rebF0 * dampF, cR = rebR0 * dampR;
            double forceF = (loadF * (slot.kcF * tyreF + cF) + cF * tyreF * G) / (slot.kcF * tyreF), forceR = (loadR * (slot.kcR * tyreR + cR) + cR * tyreR * G) / (slot.kcR * tyreR);
            double biasF = (forceF + tyreF * G) / (slot.kcF * tyreF + cF), biasR = (forceR + tyreR * G) / (slot.kcR * tyreR + cR);   // ft/s, for the report
            double sagF = forceF / kF, sagR = forceR / kR;
            if (!(sagF > 0.2 && sagF < 1.5 && sagR > 0.2 && sagR < 1.5)) throw new UxException("UntamedVehiclePhysics: a standing sag of " + F(sagF) + " / " + F(sagR) + " ft");
            double maxBump = Math.Min(slot.originOverGround - slot.proxyBelow - ProxyClear, cmH - ProbeDepth - ProbeClear);
            double bumpF = Math.Min(Math.Max(travelF - sagF, 0.5 * travelF), maxBump), bumpR = Math.Min(Math.Max(travelR - sagR, 0.5 * travelR), maxBump);

            // ---- the arms (model space: mesh - origin)
            double sF = yF - oy, sR = yR - oy;                                   // the standing wheel centres' y
            double ayF = sF + (bumpF - sagF) / 2, ayR = sR + (bumpR - sagR) / 2;  // the arms level at mid travel: the least track / wheelbase change
            double reachF = Math.Max(bumpF - (bumpF - sagF) / 2, 0.01);           // (the arm's largest height off level: half the travel)
            double reachR = Math.Max(bumpR - (bumpR - sagR) / 2, 0.01);
            double outF = slot.buggy ? wF : 0;                                   // the buggy's wheel sits a FrontTires_Width outboard of the arm's end
            // front: about Untamed's lower arm pivot (x) when the arm from there is long enough for the travel (1.6 x its reach: 39 degrees
            // at most); otherwise the shortest such arm, its pivot nearer the middle
            double pivotX = g.frontArmPivot != null && g.frontArmPivot.Length == 2 ? (g.frontArmPivot[1][0] - g.frontArmPivot[0][0]) / 2 : 0.4;
            double dyF = sF - ayF, lenF = Math.Sqrt(Sq(halfF - outF - pivotX) + dyF * dyF), axF = pivotX;
            if (!(pivotX > 0.05) || halfF - outF - pivotX <= 0 || lenF < 1.6 * reachF)
            {
                lenF = Math.Max(1.6 * reachF, 1.0);
                axF = halfF - outF - Math.Sqrt(lenF * lenF - dyF * dyF);
                if (axF < 0.1) { axF = 0.1; lenF = Math.Sqrt(Sq(halfF - outF - axF) + dyF * dyF); }
            }
            // rear: the truck's axle about Untamed's swing arm pivot (z); the buggy's trailing arms (Untamed's rear is an A-arm: no pivot to take)
            // 1.6 x their reach long, the Super Buggy's 2.35 ft at least
            double dyR = sR - ayR, lenR, azR;
            double pivotZ = g.rearArmPivot != null && g.rearArmPivot.Length == 2 ? (g.rearArmPivot[0][2] + g.rearArmPivot[1][2]) / 2 - oz : double.NaN;
            if (!slot.buggy && !double.IsNaN(pivotZ) && pivotZ - (zR - oz) > 0 && Math.Sqrt(Sq(pivotZ - (zR - oz)) + dyR * dyR) >= 1.6 * reachR)
            { azR = pivotZ; lenR = Math.Sqrt(Sq(pivotZ - (zR - oz)) + dyR * dyR); }
            else
            {
                lenR = Math.Max(1.6 * reachR, slot.buggy ? 2.35 : 4.1);
                azR = (zR - oz) + Math.Sqrt(lenR * lenR - dyR * dyR);
            }

            // ---- the engine: torque (lb ft) = HP * 5252 / RPM over rad/s; Untamed's first point (0 rpm, 0 HP) is the idle end of its first
            // segment (HP linear in rpm: a constant torque), so the curve starts at 0 rad/s with the first torque
            int peak = 0; for (int i = 1; i < hps.Length; i++) if (hps[i] > hps[peak]) peak = i;
            double cap = TorqueCap * hps[peak] * 5252 / rpms[peak];
            var knots = new List<double[]>();
            for (int i = 0; i < hps.Length && knots.Count < 9; i++)
            {
                if (!(rpms[i] > 0)) continue;
                double t = Math.Min(hps[i] * 5252 / rpms[i], cap);
                if (knots.Count == 0) knots.Add(new[] { 0.0, t });
                if (knots.Count < 9) knots.Add(new[] { rpms[i] * Math.PI / 30, t });
            }
            // ... and, as every Reflex curve, no torque at the rev limit (Engine_MaximumSpeed), RevOver past Untamed's last point. The automatic
            // gearbox (utv_force_gears.c: of the five gears the one with the most wheel torque, the engine speed capped at the limit) only
            // shifts up when the lower gear's torque at the limit falls under the next one's: with Untamed's last point (TT 280 lb ft at
            // 9098 rpm) as the limit the probe's truck stayed in first, the engine held at the limiter pushing on, to 97 ft/s.
            double lastRpm = knots[knots.Count - 1][0] * 30 / Math.PI, maxRpm = lastRpm * RevOver, maxRpm0 = RxNum(rx, "Engine_MaximumSpeed");
            knots.Add(new[] { maxRpm * Math.PI / 30, 0.0 });
            double peakTorque = 0; foreach (var k in knots) peakTorque = Math.Max(peakTorque, k[1]);

            // ---- the records
            Set(rx, "MassProps_MainBodyCMOffset", V3(cm[0], cm[1], cm[2]));
            Set(rx, "MassProps_MainBodyMass", F(body));
            Set(rx, "MassProps_FrontTireMass", F(tyreF)); Set(rx, "MassProps_RearTireMass", F(tyreR));
            Set(rx, "MassProps_MainBodyInertia", V3(inertia[0], inertia[1], inertia[2]));
            Set(rx, "MassProps_FrontTireInertia", V3(tyreInF[0] * inF, tyreInF[1] * inF, tyreInF[2] * inF));
            Set(rx, "MassProps_RearTireInertia", V3(tyreInR[0] * inR, tyreInR[1] * inR, tyreInR[2] * inR));
            Set(rx, "FrontSuspension_SpringYAttachmentPoint", F(sF + StandLength)); Set(rx, "RearSuspension_SpringYAttachmentPoint", F(sR + StandLength));
            Set(rx, "FrontSuspension_SpringRestLength", F(StandLength + sagF)); Set(rx, "RearSuspension_SpringRestLength", F(StandLength + sagR));
            Set(rx, "FrontSuspension_BottomOutLength", F(StandLength - bumpF)); Set(rx, "RearSuspension_BottomOutLength", F(StandLength - bumpR));
            Set(rx, "FrontSuspension_ShockKSpring", F(kF)); Set(rx, "RearSuspension_ShockKSpring", F(kR));
            Scale(rx, "FrontSuspension_ShockDampCompression", dampF); Scale(rx, "FrontSuspension_ShockDampDeCompression", dampF);
            Scale(rx, "RearSuspension_ShockDampCompression", dampR); Scale(rx, "RearSuspension_ShockDampDeCompression", dampR);
            Set(rx, "FrontSuspension_AArmMainBodyAttachmentVector", V3(-axF, ayF, zF - oz)); Set(rx, "FrontSuspension_AArmLength", F(lenF));
            Set(rx, "RearSuspension_TrailingArmMainBodyAttachmentVector", V3(-halfR, ayR, azR)); Set(rx, "RearSuspension_TrailingArmLength", F(lenR));
            Set(rx, "FrontTires_Radius", F(rF)); Set(rx, "FrontTires_Width", F(wF)); Set(rx, "RearTires_Radius", F(rR)); Set(rx, "RearTires_Width", F(wR));
            var curve = new StringBuilder();
            foreach (var k in knots) curve.Append(curve.Length > 0 ? "," : "").Append(F(k[0])).Append(',').Append(F(k[1]));
            UxElem tc = One(rx, "Engine_TorqueCurve");
            tc.value = curve.ToString(); tc.vtype = 1;
            SetAttr(tc, "num_knots", knots.Count.ToString(CultureInfo.InvariantCulture)); SetAttr(tc, "mleft", "0"); SetAttr(tc, "mright", "0");
            Set(rx, "Engine_MaximumSpeed", F(maxRpm)); Set(rx, "Engine_MinimumSpeed", F(minRpm));
            Scale(rx, "Engine_PeakClutchRPM", maxRpm / maxRpm0);
            ScaleCurveX(rx, "Engine_MaximumDragTorqueCurve", maxRpm / maxRpm0);   // (its x runs to the rev limit)
            Set(rx, "DriveTrain_PrimaryReduction", "1");   // Untamed has none: its final drive is the whole reduction
            for (int i = 0; i < 5; i++) Set(rx, "DriveTrain_GearRatio" + (i + 1), F(gears[i]));
            Set(rx, "DriveTrain_FinalRatio", F(finalRatio));
            // forces and torques sized for the Reflex machine's weight
            double brakeF = massRatio * rF / rF0, brakeR = massRatio * rR / rR0;
            Scale(rx, "Brakes_FrontBrakeMaxTorque", brakeF); Scale(rx, "Brakes_RearBrakeMaxTorque", brakeR);
            foreach (string tag in new[] { "FrontTires_SideSlipDragForce", "RearTires_SideSlipDragForce", "RearTires_DoughnutForce" }) ScaleAll(rx, tag, massRatio);

            // ---- the result
            var r = new Result();
            r.bxml = UxBxml.EncodeTree(rx, rxDoc.version, rxDoc.unknown);
            r.frameOrigin = new[] { (float)ox, (float)oy, (float)oz };
            r.cmOffset = new[] { (float)cm[0], (float)cm[1], (float)cm[2] };
            r.stand = new[] {
                new[] { (float)-halfF, (float)sF, (float)(zF - oz) }, new[] { (float)halfF, (float)sF, (float)(zF - oz) },
                new[] { (float)-halfR, (float)sR, (float)(zR - oz) }, new[] { (float)halfR, (float)sR, (float)(zR - oz) } };
            r.groundY = (float)(ground - oy);
            r.hang = new[] { (float)sagF, (float)sagR };
            r.bump = new[] { (float)bumpF, (float)bumpR };
            rep.Append(family).Append(" over ").Append(slot.type).Append("_vehicle\n");
            rep.Append("  stored pose: wheel centres y front ").Append(F(yF0)).Append(" rear ").Append(F(yR0)).Append(", ground lines ").Append(F(gF0)).Append(" / ").Append(F(gR0))
               .Append("; standing ground line ").Append(F(ground)).Append(" (mesh), wheel centres ").Append(F(yF)).Append(" / ").Append(F(yR)).Append('\n');
            rep.Append("  model origin (mesh) ").Append(V3(ox, oy, oz)).Append(": ").Append(F(slot.originOverGround)).Append(" ft over the ground")
               .Append(g.bodyZ != null && g.bodyZ.Length == 2 ? ", the proxy centred on the body" : ", by the wheelbase's middle (no bodyZ)").Append('\n');
            rep.Append("  mass ").Append(F(total)).Append(" slugs (").Append(F(weight)).Append(" lb; Reflex ").Append(F(total0)).Append("): body ").Append(F(body)).Append(", wheels ")
               .Append(F(tyreF)).Append(" / ").Append(F(tyreR)).Append(" (the tyres alone ").Append(F(tyreOnlyF)).Append(" / ").Append(F(tyreOnlyR)).Append(")").Append("; inertia ").Append(V3(inertia[0], inertia[1], inertia[2])).Append(slot.rxInertia ? " (the Reflex machine's)" : " (Untamed's)").Append('\n');
            rep.Append("  centre of mass: CMOffset ").Append(V3(cm[0], cm[1], cm[2])).Append(" (").Append(F(cmH)).Append(" ft over the ground as the Reflex machine's; Untamed's CofG ").Append(F(uxCmH)).Append(", ").Append(F(100 * shareF)).Append(" % on the front axle; wheel loads ")
               .Append(F(loadF)).Append(" / ").Append(F(loadR)).Append(" lb)\n");
            rep.Append("  front: attachment ").Append(V3(-axF, ayF, zF - oz)).Append(" arm ").Append(F(lenF)).Append(slot.buggy ? " + tyre width " + F(wF) : "").Append("; rear: attachment ").Append(V3(-halfR, ayR, azR)).Append(" arm ").Append(F(lenR)).Append('\n');
            rep.Append("  springs: K ").Append(F(kF)).Append(" / ").Append(F(kR)).Append(" (Reflex ").Append(F(kF0)).Append(" / ").Append(F(kR0)).Append("), dampers x").Append(F(dampF)).Append(" / x").Append(F(dampR))
               .Append("; spring y ").Append(F(sF + StandLength)).Append(" / ").Append(F(sR + StandLength)).Append(", rest ").Append(F(StandLength + sagF)).Append(" / ").Append(F(StandLength + sagR)).Append(", bottom-out ").Append(F(StandLength - bumpF)).Append(" / ").Append(F(StandLength - bumpR))
               .Append(" (sag ").Append(F(sagF)).Append(" / ").Append(F(sagR)).Append(", bump ").Append(F(bumpF)).Append(" / ").Append(F(bumpR))
               .Append("; spring force standing ").Append(F(forceF)).Append(" / ").Append(F(forceR)).Append(" lb, of it contact bias ").Append(F(forceF - loadF)).Append(" / ").Append(F(forceR - loadR))
               .Append(" lb at ").Append(F(biasF)).Append(" / ").Append(F(biasR)).Append(" ft/s)\n");
            rep.Append("  tyres: radius ").Append(F(rF)).Append(" / ").Append(F(rR)).Append(", width ").Append(F(wF)).Append(" / ").Append(F(wR)).Append('\n');
            rep.Append("  engine: ").Append(knots.Count).Append(" knots, peak ").Append(F(hps[peak])).Append(" hp at ").Append(F(rpms[peak])).Append(" rpm, torque up to ").Append(F(peakTorque)).Append(" lb ft (cap ").Append(F(cap))
               .Append("), ").Append(F(minRpm)).Append(" .. ").Append(F(maxRpm)).Append(" rpm; gears ");
            for (int i = 0; i < 5; i++) rep.Append(i > 0 ? " " : "").Append(F(gears[i]));
            rep.Append(" x final ").Append(F(finalRatio)).Append(" (top gear: ").Append(F(maxRpm * Math.PI / 30 / (gears[4] * finalRatio) * rR)).Append(" ft/s at the limiter)\n");
            rep.Append("  brakes x").Append(F(brakeF)).Append(" / x").Append(F(brakeR)).Append(", side slip drag and doughnut force x").Append(F(massRatio)).Append('\n');
            rep.Append("  stand (frame): front (+-").Append(F(halfF)).Append(' ').Append(F(sF)).Append(' ').Append(F(zF - oz)).Append(") rear (+-").Append(F(halfR)).Append(' ').Append(F(sR)).Append(' ').Append(F(zR - oz))
               .Append("), ground y ").Append(F(ground - oy)).Append('\n');
            r.report = rep.ToString();
            return r;
        }

        // ---- helpers
        static double Sq(double v) => v * v;
        static string F(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) throw new UxException("UntamedVehiclePhysics: a value is not finite");
            string s = Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);
            return s == "-0" ? "0" : s;
        }
        static string V3(double x, double y, double z) => F(x) + "," + F(y) + "," + F(z);
        static double Parse(string s, string what)
        {
            if (s == null || !double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) throw new UxException("UntamedVehiclePhysics: " + what + " is not a number ('" + s + "')");
            return v;
        }
        static double[] ParseList(string s, int n, string what)
        {
            if (s == null) throw new UxException("UntamedVehiclePhysics: " + what + " has no value");
            string[] p = s.Split(',');
            if (n > 0 && p.Length < n) throw new UxException("UntamedVehiclePhysics: " + what + " has " + p.Length + " values, not " + n);
            var v = new double[n > 0 ? n : p.Length];
            for (int i = 0; i < v.Length; i++) v[i] = Parse(p[i], what);
            return v;
        }
        static UxElem UxFind(UxElem root, string a, string b)
        {
            UxElem e = root.Find(a);
            if (e != null && b != null) e = e.Find(b);
            if (e == null || !(e.value is string)) throw new UxException("UntamedVehiclePhysics: Untamed's file has no " + a + (b != null ? "/" + b : ""));
            return e;
        }
        static double UxNum(UxElem root, string a, string b = null) => Parse(UxFind(root, a, b).Text, a + (b != null ? "/" + b : ""));
        static double[] UxList(UxElem root, string a, int n) => ParseList(UxFind(root, a, null).Text, n, a);
        static double[] UxList(UxElem root, string a, string b, int n) => ParseList(UxFind(root, a, b).Text, n, a + "/" + b);
        /// the Reflex file's single record of that name (the three-preset records are never written here)
        static UxElem One(UxElem root, string tag)
        {
            UxElem found = null; int n = 0;
            foreach (var c in root.children) if (string.Equals(c.tag, tag, StringComparison.OrdinalIgnoreCase)) { found = c; n++; }
            if (n != 1 || !(found.value is string)) throw new UxException("UntamedVehiclePhysics: the Reflex file has " + n + " records " + tag);
            return found;
        }
        static double RxNum(UxElem root, string tag) => Parse(One(root, tag).Text, tag);
        static double[] RxList(UxElem root, string tag, int n) => ParseList(One(root, tag).Text, n, tag);
        static void Set(UxElem root, string tag, string value) { UxElem e = One(root, tag); e.value = value; e.vtype = 1; }
        static void Scale(UxElem root, string tag, double k) => Set(root, tag, F(RxNum(root, tag) * k));
        /// every record of that name (a three-preset record's Sticky / Normal / Slippery values)
        static void ScaleAll(UxElem root, string tag, double k)
        {
            int n = 0;
            foreach (var c in root.children)
                if (string.Equals(c.tag, tag, StringComparison.OrdinalIgnoreCase) && c.value is string s) { c.value = F(Parse(s, tag) * k); n++; }
            if (n == 0) throw new UxException("UntamedVehiclePhysics: the Reflex file has no record " + tag);
        }
        /// a curve's knots are "x,y,x,y,...": the x scaled
        static void ScaleCurveX(UxElem root, string tag, double k)
        {
            UxElem e = One(root, tag);
            double[] v = ParseList(e.Text, 0, tag);
            var sb = new StringBuilder();
            for (int i = 0; i < v.Length; i++) sb.Append(i > 0 ? "," : "").Append(F(i % 2 == 0 ? v[i] * k : v[i]));
            e.value = sb.ToString();
        }
        static void SetAttr(UxElem e, string name, string value)
        {
            UxAttr a = e.AttrObj(name);
            if (a == null) e.attrs.Add(new UxAttr(name, value));
            else { a.type = 1; a.str = value; a.raw = null; }
        }
    }
}
