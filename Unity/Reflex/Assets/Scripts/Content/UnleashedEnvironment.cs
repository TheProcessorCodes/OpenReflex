using System.Linq;
namespace Reflex.Port.Content
{
    public sealed partial class ReflexLevelContent
    {
        ReflexLevelContent unleashedEnvironment;
        void ApplyUnleashedEnvironment()
        {
            var entry=UnleashedLevels.Bound;
            if(entry?.level!=level)return;
            ApplyUnleashedDonor(entry);
            // An MX Unleashed national's own fog (level.json's source_fog), over whichever donor rig it has: the 2004 game fades the land
            // around the track into its fog colour and draws nothing past the fog's end (768 ft). Here the fog starts where the game's
            // does, in its colour, and is whole at UnleashedSourceFogReach times its end: the far side of the track stays in sight, and
            // the repeated land beyond and the level's edge (2,000 ft from the middle) are in the haze as they are in the game.
            var f=entry.source_fog;
            if(f!=null&&f.Length==5&&f[4]>f[3]&&f[3]>=0)
            {
                lighting.fogColorStart=lighting.fogColorEnd=new UnityEngine.Color(f[0],f[1],f[2],0);
                lighting.fogAmountStart=0f;lighting.fogAmountEnd=1f;
                lighting.fogDistanceStart=f[3];lighting.fogDistanceEnd=f[4]*UnleashedSourceFogReach;
            }
        }
        const float UnleashedSourceFogReach=2.5f;
        void ApplyUnleashedDonor(UnleashedLevels.Entry entry)
        {
            if(string.IsNullOrEmpty(entry.environment_donor)||entry.environment_donor=="NAT_Concord")
            {
                // A day level keeps Concord's own light, and with it Concord's distance fog: a wood's haze, a fifth of the fog colour at 250 ft.
                // Inside a stadium that is a bright glow over the far stands (Jackson), and MX Unleashed's open venues are hazed over the same way.
                // There the fog starts further out and stays light (as ExperimentalMtxLighting does for the MTX venues).
                if(UnleashedImport.UnTrackId.IsSupercross(entry.source_id)||UnleashedImport.UnTrackId.IsMxu(entry.source_id))
                {
                    lighting.fogAmountStart=0f;lighting.fogAmountEnd*=.35f;lighting.fogDistanceEnd*=3f;lighting.fogDistanceStart=lighting.fogDistanceEnd*.35f;
                }
                return;
            }
            var donor=new ReflexLevelContent(entry.environment_donor,"FreeRide");
            donor.Open();donor.ReadScene();donor.ParseLighting();
            unleashedEnvironment=donor;lighting=donor.lighting;
            // Baked spatial lighting belongs to the donor's geometry; retain only its rig.
            colorReferenceName=null;lighting.colorReference=UnityEngine.Vector4.one;
            var skies=donor.entities.Where(e=>e.Type=="SkyRSData").ToList();
            if(skies.Count>0) { entities.RemoveAll(e=>e.Type=="SkyRSData");entities.AddRange(skies); }
        }
    }
}
