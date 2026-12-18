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

    private class PairRecord
    {
        public float Distance;
        public string Trend;
        public DateTime LastSeen;
        public DateTime LastReport;
    }

    private Dictionary<int, OfficerRecord> officers =
        new Dictionary<int, OfficerRecord>();

    private Dictionary<string, PairRecord> pairs =
        new Dictionary<string, PairRecord>();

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

            WriteLog("PHASE 1E SOCIAL INTELLIGENCE INITIALIZED");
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
                "~b~[LSPatrol Enhancement]~s~ Social intelligence online.",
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

            List<Ped> visibleOfficers = new List<Ped>();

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

                visibleOfficers.Add(officer);
            }

            // Process each officer.
            foreach (Ped officer in visibleOfficers)
            {
                int handle = officer.Handle;

                detected.Add(handle);
                total++;

                bool combat = Function.Call<bool>(
                    Hash.IS_PED_IN_COMBAT, handle, 0);

                bool shooting = Function.Call<bool>(
                    Hash.IS_PED_SHOOTING, handle);

                bool armed = Function.Call<bool>(
                    Hash.IS_PED_ARMED, handle, 7);

                bool inVehicle = Function.Call<bool>(
                    Hash.IS_PED_IN_ANY_VEHICLE, handle, false);

                float speed = Function.Call<float>(
                    Hash.GET_ENTITY_SPEED, handle);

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

                // Count nearby officers using the same 60m scan.
                int nearbyOfficers = 0;

                foreach (Ped other in visibleOfficers)
                {
                    if (other.Handle == handle)
                        continue;

                    float distance =
                        officer.Position.DistanceTo(other.Position);

                    if (distance <= 10f)
                        nearbyOfficers++;
                }

                // Count nearby non-officer pedestrians.
                int nearbyCivilians = 0;

                Ped[] localPeople =
                    World.GetNearbyPeds(officer, 10f);

                foreach (Ped person in localPeople)
                {
                    if (person == null || !person.Exists())
                        continue;

                    if (person.Handle == handle)
                        continue;

                    if (person.PedType != PedType.Cop)
                        nearbyCivilians++;
                }

                if (nearbyOfficers > 0)
                    groupedCount++;

                string context =
                    "OFFICERS: " + nearbyOfficers +
                    " | OTHER PEDS: " + nearbyCivilians;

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

                if (stateChanged || contextChanged ||
                    weaponChanged ||
                    (DateTime.UtcNow - record.LastReport)
                        .TotalSeconds >= 15)
                {
                    float playerDistance =
                        officer.Position.DistanceTo(player.Position);

                    double duration =
                        (DateTime.UtcNow -
                        record.LastStateChange).TotalSeconds;

                    WriteLog(
                        "OFFICER ID: " + handle +
                        " | STATE: " + state +
                        " | PLAYER DISTANCE: " +
                        playerDistance.ToString("0.0") + "m" +
                        " | WEAPON EQUIPPED: " + armed +
                        " | SPEED: " + speed.ToString("0.0") +
                        " | CONTEXT: " + context +
                        " | STATE DURATION: " +
                        duration.ToString("0") + "s");

                    record.State = state;
                    record.Context = context;
                    record.Armed = armed;
                    record.LastReport = DateTime.UtcNow;
                }
            }

            // Process unique officer pairs.
            HashSet<string> seenPairs = new HashSet<string>();

            for (int i = 0; i < visibleOfficers.Count; i++)
            {
                for (int j = i + 1; j < visibleOfficers.Count; j++)
                {
                    Ped first = visibleOfficers[i];
                    Ped second = visibleOfficers[j];

                    float distance =
                        first.Position.DistanceTo(second.Position);

                    if (distance > 10f)
                        continue;

                    int low = Math.Min(first.Handle, second.Handle);
                    int high = Math.Max(first.Handle, second.Handle);

                    string key = low + "_" + high;

                    seenPairs.Add(key);

                    PairRecord pair;

                    if (!pairs.TryGetValue(key, out pair))
                    {
                        pair = new PairRecord();

                        pair.Distance = distance;
                        pair.Trend = "INITIAL";
                        pair.LastSeen = DateTime.UtcNow;
                        pair.LastReport = DateTime.MinValue;

                        pairs[key] = pair;

                        WriteLog(
                            "OFFICER GROUP DETECTED | PAIR: " +
                            key + " | DISTANCE: " +
                            distance.ToString("0.0") + "m");

                        continue;
                    }

                    float change = distance - pair.Distance;

                    string trend;

                    if (change < -0.75f)
                        trend = "APPROACHING";
                    else if (change > 0.75f)
                        trend = "SEPARATING";
                    else
                        trend = "STAYING TOGETHER";

                    bool trendChanged = pair.Trend != trend;

                    pair.Distance = distance;
                    pair.LastSeen = DateTime.UtcNow;

                    if (trendChanged ||
                        (DateTime.UtcNow - pair.LastReport)
                            .TotalSeconds >= 15)
                    {
                        WriteLog(
                            "GROUP BEHAVIOUR | PAIR: " + key +
                            " | TREND: " + trend +
                            " | DISTANCE: " +
                            distance.ToString("0.0") + "m");

                        pair.Trend = trend;
                        pair.LastReport = DateTime.UtcNow;
                    }
                }
            }

            // Clean up officers no longer detected.
            List<int> lostOfficers = new List<int>();

            foreach (KeyValuePair<int, OfficerRecord> entry
                in officers)
            {
                if (!detected.Contains(entry.Key) &&
                    (DateTime.UtcNow - entry.Value.LastSeen)
                        .TotalSeconds > 12)
                {
                    lostOfficers.Add(entry.Key);
                }
            }

            foreach (int id in lostOfficers)
            {
                WriteLog(
                    "OFFICER NO LONGER TRACKED | ID: " + id);

                officers.Remove(id);
            }

            // Clean up officer pairs that are no longer nearby.
            List<string> lostPairs = new List<string>();

            foreach (KeyValuePair<string, PairRecord> entry
                in pairs)
            {
                if (!seenPairs.Contains(entry.Key) &&
                    (DateTime.UtcNow - entry.Value.LastSeen)
                        .TotalSeconds > 12)
                {
                    lostPairs.Add(entry.Key);
                }
            }

            foreach (string key in lostPairs)
            {
                WriteLog(
                    "OFFICER GROUP NO LONGER DETECTED | PAIR: " +
                    key);

                pairs.Remove(key);
            }

            WriteLog(
                "PHASE 1E SCAN SUMMARY" +
                " | Officers: " + total +
                " | Combat: " + combatCount +
                " | Vehicles: " + vehicleCount +
                " | Walking: " + walkingCount +
                " | Stationary: " + stationaryCount +
                " | Grouped Officers: " + groupedCount +
                " | Active Pairs: " + pairs.Count);
        }
        catch (Exception ex)
        {
            WriteLog("SOCIAL INTELLIGENCE ERROR: " + ex.Message);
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
