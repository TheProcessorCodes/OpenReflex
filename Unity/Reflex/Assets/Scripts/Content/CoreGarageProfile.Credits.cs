using System;
using Reflex.Port.RxCore;

namespace Reflex.Port.Content
{
    public static partial class CoreGarageProfile
    {
        /// The expanded career's progress files (OpenFrontEnd/CareerExStore.cs) are written as the profile is.
        internal static void WriteAtomicFile(string path, string json) => WriteAtomic(path, json);

        /// Pays credits into the shared wallet: PlayerRider AccountBalance and TotalEarnings (as the core's rx_career_shop_add_credits).
        /// Menus only: false (Error says why) while a ride session is open, when the profile cannot be read or saved, on an overflow, or for
        /// an amount under 1. Never throws.
        public static bool AddCredits(int amount)
        {
            if (amount <= 0) return false;
            lock (gate)
            {
                try
                {
                    return OpenReflexSimulation.WithoutActivePlayerSession(() => Change(p =>
                    {
                        var r = p.T("PlayerRider");
                        Set(r, "AccountBalance", 0, checked(r.Int("AccountBalance", 0, 0) + amount));
                        Set(r, "TotalEarnings", 0, checked(r.Int("TotalEarnings", 0, 0) + amount));
                    }));
                }
                catch (Exception e) { Error = "Credits were not paid: " + e.Message; return false; }
            }
        }
    }
}
