
using System;
using System.IO;
using System.Collections.Generic;
using GTA;
using GTA.Native;

public class LSPatrolEnhancement : Script
{
    private class OfficerRecord
    {
        public int Handle;
        public string State;
        public bool Armed;
        public DateTime LastSeen;
        public DateTime LastReport;
    }

    private Dictionary<int, OfficerRecord> officers =
        new Dictionary<int, OfficerRecord>();

    private string logPath;
    private bool initialized;
    private DateTime nextScan = DateTime.MinValue;

    public LSPatrolEnhancement()
    {
        try
        {
            string baseDir = Path.GetDirectoryName(
                typeof(LSPatrolEnhancement).Assembly.Location);

            string folder = Path.Combine(
                baseDir, "LSPatrolEnhancement");

            Directory.CreateDirectory(folder);

            logPath = Path.Combine(folder, "intelligence.log");

            WriteLog("OFFICER TRACKING SYSTEM INITIALIZED");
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
                "~b~[LSPatrol Enhancement]~s~ Officer tracking online.",
                true);
        }

        if (DateTime.UtcNow < nextScan) return;

        nextScan = DateTime.UtcNow.AddSeconds(3);

        ScanOfficers(player);
    }

    private void ScanOfficers(Ped player)
    {
        try
        {
            Ped[] nearby = World.GetNearbyPeds(player, 60f);

            HashSet<int> detected = new HashSet<int>();

            int total = 0;
            int combatCount = 0;
            int vehicleCount = 0;
            int walkingCount = 0;
            int stationaryCount = 0;

            foreach (Ped officer in nearby)
            {
                if (officer == null || !officer.Exists())
                    continue;

                if (officer.PedType != PedType.Cop)
                    continue;

                int handle = officer.Handle;

                detected.Add(handle);
                total++;

                bool combat = Function.Call<bool>(
                    Hash.IS_PED_IN_COMBAT,
                    handle, 0);

                bool shooting = Function.Call<bool>(
                    Hash.IS_PED_SHOOTING,
                    handle);

                bool armed = Function.Call<bool>(
                    Hash.IS_PED_ARMED,
                    handle, 7);

                bool inVehicle = Function.Call<bool>(
                    Hash.IS_PED_IN_ANY_VEHICLE,
                    handle, false);

                float speed = Function.Call<float>(
                    Hash.GET_ENTITY_SPEED,
                    handle);

                string state;

                if (combat || shooting)
                {
                    state = "COMBAT";
                    combatCount++;
                }
                else if (inVehicle)
                {
                    state = speed > 2.0f
                        ? "DRIVING"
                        : "IN VEHICLE - STOPPED";

                    vehicleCount++;
                }
                else if (speed > 0.8f)
                {
                    state = "WALKING";
                    walkingCount++;
                }
                else
                {
                    state = "STATIONARY - POSSIBLE INTERACTION";
                    stationaryCount++;
                }

                OfficerRecord record;

                if (!officers.TryGetValue(handle, out record))
                {
                    record = new OfficerRecord();

                    record.Handle = handle;
                    record.State = "";
                    record.LastSeen = DateTime.UtcNow;
                    record.LastReport = DateTime.MinValue;

                    officers[handle] = record;

                    WriteLog(
                        "NEW OFFICER TRACKED | ID: " + handle);
                }

                bool changed =
                    record.State != state ||
                    record.Armed != armed;

                record.LastSeen = DateTime.UtcNow;

                if (changed ||
                    (DateTime.UtcNow - record.LastReport).TotalSeconds >= 15)
                {
                    float distance =
                        officer.Position.DistanceTo(player.Position);

                    WriteLog(
                        "OFFICER ID: " + handle +
                        " | STATE: " + state +
                        " | DISTANCE: " + distance.ToString("0.0") + "m" +
                        " | ARMED: " + armed +
                        " | SPEED: " + speed.ToString("0.0"));

                    record.State = state;
                    record.Armed = armed;
                    record.LastReport = DateTime.UtcNow;
                }
            }

            List<int> lost = new List<int>();

            foreach (KeyValuePair<int, OfficerRecord> entry in officers)
            {
                if ((DateTime.UtcNow - entry.Value.LastSeen)
                    .TotalSeconds > 12)
                {
                    lost.Add(entry.Key);
                }
            }

            foreach (int id in lost)
            {
                WriteLog("OFFICER NO LONGER TRACKED | ID: " + id);
                officers.Remove(id);
            }

            WriteLog(
                "SCAN SUMMARY | Total: " + total +
                " | Combat: " + combatCount +
                " | Vehicles: " + vehicleCount +
                " | Walking: " + walkingCount +
                " | Stationary: " + stationaryCount);
        }
        catch (Exception ex)
        {
            WriteLog("TRACKING ERROR: " + ex.Message);
        }
    }

    private void WriteLog(string message)
    {
        try
        {
            if (string.IsNullOrEmpty(logPath)) return;

            File.AppendAllText(
                logPath,
                DateTime.Now.ToString("HH:mm:ss") +
                " | " + message +
                Environment.NewLine);
        }
        catch { }
    }
}
