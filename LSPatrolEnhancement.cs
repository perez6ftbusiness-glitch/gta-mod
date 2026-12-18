using System;
using System.IO;
using GTA;

public class LSPatrolEnhancement : Script
{
    private bool announced = false;

    public LSPatrolEnhancement()
    {
        try
        {
            string baseDir = Path.GetDirectoryName(typeof(LSPatrolEnhancement).Assembly.Location);
            string logDir = Path.Combine(baseDir, "LSPatrolEnhancement");
            Directory.CreateDirectory(logDir);

            string entry = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                " [LOADED] LSPatrolEnhancement.dll initialized | SHVDN3 Version: " +
                typeof(Script).Assembly.GetName().Version + Environment.NewLine;

            File.AppendAllText(Path.Combine(logDir, "startup.log"), entry);
        }
        catch
        {
        }

        Tick += OnTick;
    }

    private void OnTick(object sender, EventArgs e)
    {
        if (announced || Game.IsLoading) return;

        Ped player = Game.Player.Character;
        if (player == null || !player.Exists()) return;

        announced = true;
        GTA.UI.Notification.PostTicker(
            "~b~[LSPatrol Enhancement]~s~ Compatibility test loaded (~g~OK~s~).",
            true
        );
    }
}
