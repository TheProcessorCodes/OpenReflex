using System;

namespace Reflex.Port.RxCore
{
    /// AI BIKES (rx_api.h rx_session_set_ai_bikes; B.R.A.A.P.'s BIKE, issue #55): the vehicles an event's computer riders line up on, in the
    /// order they join: rows * per * 2 ints, (VehicleTypeId, AIVehicleId) pairs, a negative type ending a row. owner: the game's own
    /// record of the draw (Content/ReflexBraap.Bikes.cs BraapDraw), carried with the session it was made for.
    public sealed class RxAiBikeWishes
    {
        public int[] pairs = new int[0];
        public int rows, per = 1;
        public object owner;
    }

    /// The game's side fills Prepare (this assembly does not know the rosters). OpenReflexSimulation asks it on the main thread when an
    /// event's session is made (exhibition: no career, test ride, tutorial, load arena or challenge), because the core makes the riders
    /// inside the event load. Null: the game's own picks.
    public static class RxAiBikes
    {
        public static Func<bool, RxAiBikeWishes> Prepare;
    }
}
