
using System;
using System.IO;
using GTA;
using GTA.Native;

public class LSPatrolEnhancement : Script
{
    private bool initialized = false;
    private string logPath;
    private DateTime nextScan = DateTime.MinValue;

    public LSPatrolEnhancement()
    {
        try
        {
            string baseDir = Path.GetDirectoryName(
                typeof(LSPatrolEnhancement).Assembly.Location);

            string logDir = Path.Combine(
                baseDir, "LSPatrolEnhancement");

            Directory.CreateDirectory(logDir);
            logPath = Path.Combine(logDir, "intelligence.log");
        }
        catch { }

        Tick += OnTick;
    }

    private void OnTick(object sender, EventArgs e)
    {
        if (Game.IsLoading) return;

        Ped player = Game.Player.Character;
        if (player == null || !player.Exists()) return;

        if (!initialized)
        {
            initialized = true;

            GTA.UI.Notification.PostTicker(
                "~b~[LSPatrol Enhancement]~s~ Live officer observation active.",
                true
            );
        }

        if (DateTime.UtcNow < nextScan) return;

        nextScan = DateTime.UtcNow.AddSeconds(3);

        ObserveNearbyOfficers(player);
    }

    private void ObserveNearbyOfficers(Ped player)
    {
        try
        {
            Ped[] nearby = World.GetNearbyPeds(player, 60f);

            int officers = 0;
            int inCombat = 0;
            int armed = 0;

            foreach (Ped officer in nearby)
            {
                if (officer == null || !officer.Exists())
                    continue;

                if (officer.PedType != PedType.Cop)
                    continue;

                officers++;

                bool combat = Function.Call<bool>(
                    Hash.IS_PED_IN_COMBAT,
                    officer.Handle, 0
                );

                bool hasWeapon = Function.Call<bool>(
                    Hash.IS_PED_ARMED,
                    officer.Handle, 7
                );

                if (combat) inCombat++;
                if (hasWeapon) armed++;

                float distance = officer.Position.DistanceTo(
                    player.Position
                );

                File.AppendAllText(
                    logPath,
                    DateTime.Now.ToString("HH:mm:ss") +
                    " | Officer detected" +
                    " | Distance: " + distance.ToString("0.0") + "m" +
                    " | Combat: " + combat +
                    " | Armed: " + hasWeapon +
                    Environment.NewLine
                );
            }

            File.AppendAllText(
                logPath,
                DateTime.Now.ToString("HH:mm:ss") +
                " | SCAN SUMMARY | Officers: " + officers +
                " | In combat: " + inCombat +
                " | Armed: " + armed +
                Environment.NewLine
            );
        }
        catch (Exception ex)
        {
            try
            {
                File.AppendAllText(
                    logPath,
                    "SCAN ERROR: " + ex.Message +
                    Environment.NewLine
                );
            }
            catch { }
        }
    }
}
