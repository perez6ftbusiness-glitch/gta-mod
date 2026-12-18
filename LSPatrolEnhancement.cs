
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
        public string Context;
        public bool Armed;
        public DateTime LastSeen;
        public DateTime LastReport;
        public DateTime LastStateChange;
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

            WriteLog("PHASE 1D CONTEXT AWARENESS INITIALIZED");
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
                "~b~[LSPatrol Enhancement]~s~ Context awareness online.",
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
            int groupedCount = 0;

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

                if (shooting)
                {
                    state = "SHOOTING";
                    combatCount++;
                }
                else if (combat)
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
                    state = "STATIONARY - IDLE";
                    stationaryCount++;
                }

                // Examine the officer's immediate surroundings.
                Ped[] nearbyPeople =
                    World.GetNearbyPeds(officer, 10f);

                int nearbyOfficers = 0;
                int nearbyOthers = 0;

                foreach (Ped person in nearbyPeople)
                {
                    if (person == null || !person.Exists())
                        continue;

                    if (person.Handle == handle)
                        continue;

                    if (person.PedType == PedType.Cop)
                        nearbyOfficers++;
                    else
                        nearbyOthers++;
                }

                string context;

                if (nearbyOfficers > 0)
                {
                    context = "NEAR OFFICERS: " +
                        nearbyOfficers;

                    groupedCount++;
                }
                else
                {
                    context = "NO NEARBY OFFICERS";
                }

                context += " | OTHER PEDS: " + nearbyOthers;

                OfficerRecord record;

                if (!officers.TryGetValue(handle, out record))
                {
                    record = new OfficerRecord();

                    record.Handle = handle;
                    record.State = "";
                    record.Context = "";
                    record.Armed = armed;
                    record.LastSeen = DateTime.UtcNow;
                    record.LastReport = DateTime.MinValue;
                    record.LastStateChange = DateTime.UtcNow;

                    officers[handle] = record;

                    WriteLog(
                        "NEW OFFICER TRACKED | ID: " + handle);
                }

                bool stateChanged = record.State != state;
                bool contextChanged = record.Context != context;
                bool weaponChanged = record.Armed != armed;

                record.LastSeen = DateTime.UtcNow;

                if (stateChanged)
                {
                    record.LastStateChange = DateTime.UtcNow;

                    WriteLog(
                        "BEHAVIOUR CHANGE | ID: " + handle +
                        " | NEW STATE: " + state);
                }

                if (stateChanged ||
                    contextChanged ||
                    weaponChanged ||
                    (DateTime.UtcNow - record.LastReport)
                        .TotalSeconds >= 15)
                {
                    float distance =
                        officer.Position.DistanceTo(player.Position);

                    double stateDuration =
                        (DateTime.UtcNow -
                        record.LastStateChange).TotalSeconds;

                    WriteLog(
                        "OFFICER ID: " + handle +
                        " | STATE: " + state +
                        " | DISTANCE: " +
                        distance.ToString("0.0") + "m" +
                        " | WEAPON EQUIPPED: " + armed +
                        " | SPEED: " + speed.ToString("0.0") +
                        " | CONTEXT: " + context +
                        " | STATE DURATION: " +
                        stateDuration.ToString("0") + "s");

                    record.State = state;
                    record.Context = context;
                    record.Armed = armed;
                    record.LastReport = DateTime.UtcNow;
                }
            }

            // Remove officers that have left the scan area.
            List<int> lost = new List<int>();

            foreach (KeyValuePair<int, OfficerRecord> entry
                in officers)
            {
                if (!detected.Contains(entry.Key) &&
                    (DateTime.UtcNow - entry.Value.LastSeen)
                        .TotalSeconds > 12)
                {
                    lost.Add(entry.Key);
                }
            }

            foreach (int id in lost)
            {
                WriteLog(
                    "OFFICER NO LONGER TRACKED | ID: " + id);

                officers.Remove(id);
            }

            WriteLog(
                "PHASE 1D SCAN SUMMARY" +
                " | Total: " + total +
                " | Combat: " + combatCount +
                " | Vehicles: " + vehicleCount +
                " | Walking: " + walkingCount +
                " | Stationary: " + stationaryCount +
                " | Near Other Officers: " + groupedCount);
        }
        catch (Exception ex)
        {
            WriteLog("CONTEXT AWARENESS ERROR: " + ex.Message);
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
