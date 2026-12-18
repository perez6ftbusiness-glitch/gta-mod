using System;
using System.IO;
using System.Collections.Generic;
using GTA;
using GTA.Native;
using GTA.Math;

public class LSPatrolEnhancement : Script
{
    private class OfficerRecord
    {
        public int Handle;
        public Ped Entity;

        public string State;
        public string Context;

        public bool Armed;
        public bool InCombat;
        public bool Shooting;

        public int TargetHandle;
        public string TargetClass;

        public DateTime LastSeen;
        public DateTime LastReport;
        public DateTime LastStateChange;
        public DateTime LastTargetReport;
    }

    private class PairRecord
    {
        public float SmoothedDistance;
        public string Status;
        public string CandidateStatus;
        public int CandidateCount;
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
    private DateTime nextFastScan = DateTime.MinValue;
    private DateTime nextMonitorReport = DateTime.MinValue;

    private int rapidChecks;
    private int rapidShootingEvents;
    private int rapidErrors;

    private int targetChecks;
    private int targetIdentified;
    private int targetErrors;

    private const ulong COMBAT_TARGET_NATIVE =
        0x32C27A11307B01CCUL;

    public LSPatrolEnhancement()
    {
        try
        {
            string baseDir = Path.GetDirectoryName(
                typeof(LSPatrolEnhancement).Assembly.Location);

            string folder = Path.Combine(
                baseDir,
                "LSPatrolEnhancement");

            Directory.CreateDirectory(folder);

            logPath = Path.Combine(
                folder,
                "intelligence.log");

            WriteLog(
                "PHASE 1I THREAT CONTEXT INTELLIGENCE INITIALIZED");

            WriteLog(
                "PHASE 1H.1 RAPID GUNFIRE MONITOR PRESERVED");

            WriteLog(
                "PHASE 1I COMBAT TARGET NATIVE: 0x32C27A11307B01CC");
        }
        catch { }

        Tick += OnTick;
    }

    private void OnTick(object sender, EventArgs e)
    {
        if (Game.IsLoading)
            return;

        Ped player = Game.Player.Character;

        if (player == null || !player.Exists())
            return;

        if (!initialized)
        {
            initialized = true;

            GTA.UI.Notification.PostTicker(
                "~b~[LSPatrol Enhancement]~s~ Phase 1I online.",
                true);
        }

        DateTime now = DateTime.UtcNow;

        // Rapid gunfire monitoring.
        if (now >= nextFastScan)
        {
            nextFastScan = now.AddMilliseconds(100);
            FastShootingScan();
        }

        // Full intelligence scan.
        if (now >= nextScan)
        {
            nextScan = now.AddSeconds(3);
            ScanOfficers(player);
        }

        // Periodic statistics.
        if (now >= nextMonitorReport)
        {
            nextMonitorReport = now.AddSeconds(15);

            WriteLog(
                "PHASE 1I MONITOR STATISTICS" +
                " | SHOOTING CHECKS: " + rapidChecks +
                " | SHOOTING EVENTS: " + rapidShootingEvents +
                " | SHOOTING ERRORS: " + rapidErrors +
                " | TARGET CHECKS: " + targetChecks +
                " | TARGETS IDENTIFIED: " + targetIdentified +
                " | TARGET ERRORS: " + targetErrors +
                " | TRACKED OFFICERS: " + officers.Count);

            rapidChecks = 0;
            rapidShootingEvents = 0;
            rapidErrors = 0;

            targetChecks = 0;
            targetIdentified = 0;
            targetErrors = 0;
        }
    }

    // ==========================================
    // PHASE 1H.1 RAPID SHOOTING MONITOR
    // ==========================================

    private void FastShootingScan()
    {
        try
        {
            List<OfficerRecord> snapshot =
                new List<OfficerRecord>(officers.Values);

            foreach (OfficerRecord record in snapshot)
            {
                try
                {
                    if (record.Entity == null ||
                        !record.Entity.Exists())
                        continue;

                    if (record.Entity.Handle != record.Handle)
                        continue;

                    rapidChecks++;

                    bool shooting = Function.Call<bool>(
                        Hash.IS_PED_SHOOTING,
                        record.Handle);

                    if (shooting != record.Shooting)
                    {
                        record.Shooting = shooting;

                        if (shooting)
                        {
                            rapidShootingEvents++;

                            WriteLog(
                                "RAPID THREAT ALERT" +
                                " | OFFICER: " + record.Handle +
                                " | EVENT: SHOOTING STARTED");
                        }
                        else
                        {
                            WriteLog(
                                "SHOOTING EVENT ENDED" +
                                " | OFFICER: " + record.Handle);
                        }
                    }
                }
                catch (Exception ex)
                {
                    rapidErrors++;

                    WriteLog(
                        "INDIVIDUAL SHOOTING CHECK ERROR" +
                        " | OFFICER: " + record.Handle +
                        " | ERROR: " + ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            rapidErrors++;

            WriteLog(
                "FAST SHOOTING MONITOR ERROR: " +
                ex.Message);
        }
    }

    // ==========================================
    // PHASE 1I COMBAT TARGET INTELLIGENCE
    // ==========================================

    private string IdentifyCombatTarget(
        int officerHandle,
        int playerHandle,
        out int targetHandle)
    {
        targetHandle = 0;

        try
        {
            targetChecks++;

            int result = Function.Call<int>(
                (Hash)COMBAT_TARGET_NATIVE,
                officerHandle,
                false);

            if (result == 0)
                return "NO IDENTIFIED TARGET";

            if (!Function.Call<bool>(
                Hash.DOES_ENTITY_EXIST,
                result))
            {
                return "INVALID TARGET";
            }

            targetHandle = result;

            // Is the officer targeting the player?
            if (result == playerHandle)
            {
                targetIdentified++;

                return "PLAYER";
            }

            // Is the target a pedestrian?
            bool isPed = Function.Call<bool>(
                Hash.IS_ENTITY_A_PED,
                result);

            if (isPed)
            {
                Ped targetPed = new Ped(result);

                if (targetPed == null ||
                    !targetPed.Exists())
                {
                    return "INVALID PEDESTRIAN";
                }

                if (targetPed.PedType == PedType.Cop)
                {
                    targetIdentified++;

                    return "POLICE OFFICER";
                }

                targetIdentified++;

                return "CIVILIAN / OTHER PEDESTRIAN";
            }

            // Is the target a vehicle?
            bool isVehicle = Function.Call<bool>(
                Hash.IS_ENTITY_A_VEHICLE,
                result);

            if (isVehicle)
            {
                targetIdentified++;

                return "VEHICLE";
            }

            targetIdentified++;

            return "OTHER ENTITY";
        }
        catch (Exception ex)
        {
            targetErrors++;

            WriteLog(
                "COMBAT TARGET NATIVE ERROR" +
                " | OFFICER: " + officerHandle +
                " | ERROR: " + ex.Message);

            return "TARGET CHECK ERROR";
        }
    }

    private void UpdateTargetIntelligence(
        OfficerRecord record,
        Ped player,
        bool combat,
        bool shooting)
    {
        try
        {
            // Only investigate combat-related situations.
            if (!combat && !shooting)
            {
                if (record.TargetHandle != 0 ||
                    record.TargetClass != "NO IDENTIFIED TARGET")
                {
                    record.TargetHandle = 0;
                    record.TargetClass = "NO IDENTIFIED TARGET";

                    WriteLog(
                        "COMBAT TARGET CLEARED" +
                        " | OFFICER: " + record.Handle);
                }

                return;
            }

            int targetHandle;

            string targetClass = IdentifyCombatTarget(
                record.Handle,
                player.Handle,
                out targetHandle);

            bool targetChanged =
                record.TargetHandle != targetHandle ||
                record.TargetClass != targetClass;

            if (targetChanged)
            {
                record.TargetHandle = targetHandle;
                record.TargetClass = targetClass;

                WriteLog(
                    "COMBAT TARGET CHANGE" +
                    " | OFFICER: " + record.Handle +
                    " | TARGET ID: " + targetHandle +
                    " | TARGET CLASS: " + targetClass +
                    " | IN COMBAT: " + combat +
                    " | SHOOTING: " + shooting);
            }

            if ((DateTime.UtcNow -
                 record.LastTargetReport).TotalSeconds >= 15)
            {
                WriteLog(
                    "COMBAT TARGET REPORT" +
                    " | OFFICER: " + record.Handle +
                    " | TARGET ID: " + targetHandle +
                    " | TARGET CLASS: " + targetClass);

                record.LastTargetReport = DateTime.UtcNow;
            }
        }
        catch (Exception ex)
        {
            WriteLog(
                "TARGET INTELLIGENCE ERROR" +
                " | OFFICER: " + record.Handle +
                " | ERROR: " + ex.Message);
        }
    }

    // ==========================================
    // MOVEMENT SIMILARITY
    // ==========================================

    private float GetMovementSimilarity(
        int first,
        int second)
    {
        try
        {
            Vector3 a = Function.Call<Vector3>(
                Hash.GET_ENTITY_VELOCITY,
                first);

            Vector3 b = Function.Call<Vector3>(
                Hash.GET_ENTITY_VELOCITY,
                second);

            float lengthA = (float)Math.Sqrt(
                a.X * a.X +
                a.Y * a.Y +
                a.Z * a.Z);

            float lengthB = (float)Math.Sqrt(
                b.X * b.X +
                b.Y * b.Y +
                b.Z * b.Z);

            if (lengthA < 0.8f ||
                lengthB < 0.8f)
                return 0f;

            float dot =
                (a.X * b.X +
                 a.Y * b.Y +
                 a.Z * b.Z) /
                (lengthA * lengthB);

            return Math.Max(
                -1f,
                Math.Min(1f, dot));
        }
        catch
        {
            return 0f;
        }
    }

    // ==========================================
    // OFFICER PAIR INTELLIGENCE
    // ==========================================

    private void UpdatePair(
        string key,
        Ped first,
        Ped second,
        float distance)
    {
        PairRecord pair;

        if (!pairs.TryGetValue(key, out pair))
        {
            if (distance > 10f)
                return;

            pair = new PairRecord();

            pair.SmoothedDistance = distance;
            pair.Status = "GROUPED";
            pair.CandidateStatus = "GROUPED";
            pair.CandidateCount = 0;
            pair.LastSeen = DateTime.UtcNow;
            pair.LastReport = DateTime.MinValue;

            pairs[key] = pair;

            WriteLog(
                "OFFICER GROUP DETECTED | PAIR: " +
                key +
                " | DISTANCE: " +
                distance.ToString("0.0") +
                "m | STATUS: GROUPED");

            return;
        }

        if (distance > 14f)
        {
            if (pair.Status != "SEPARATED")
            {
                pair.Status = "SEPARATED";
                pair.CandidateStatus = "SEPARATED";
                pair.CandidateCount = 0;

                WriteLog(
                    "GROUP STATUS CHANGE | PAIR: " +
                    key +
                    " | STATUS: SEPARATED" +
                    " | DISTANCE: " +
                    distance.ToString("0.0") +
                    "m");
            }

            return;
        }

        pair.LastSeen = DateTime.UtcNow;

        float previousDistance =
            pair.SmoothedDistance;

        pair.SmoothedDistance =
            previousDistance * 0.65f +
            distance * 0.35f;

        float change =
            pair.SmoothedDistance -
            previousDistance;

        float similarity =
            GetMovementSimilarity(
                first.Handle,
                second.Handle);

        float speedA = Function.Call<float>(
            Hash.GET_ENTITY_SPEED,
            first.Handle);

        float speedB = Function.Call<float>(
            Hash.GET_ENTITY_SPEED,
            second.Handle);

        string proposedStatus;

        if (speedA > 0.8f &&
            speedB > 0.8f &&
            similarity >= 0.65f)
        {
            proposedStatus = "MOVING TOGETHER";
        }
        else if (speedA > 0.8f &&
                 speedB > 0.8f &&
                 similarity <= -0.20f)
        {
            proposedStatus = "SEPARATING";
        }
        else if (change > 0.45f)
        {
            proposedStatus = "SEPARATING";
        }
        else if (change < -0.45f)
        {
            proposedStatus = "APPROACHING";
        }
        else if (distance <= 10f)
        {
            proposedStatus = "GROUPED";
        }
        else
        {
            proposedStatus = "SEPARATING";
        }

        if (proposedStatus == pair.Status)
        {
            pair.CandidateStatus = proposedStatus;
            pair.CandidateCount = 0;
        }
        else
        {
            if (pair.CandidateStatus != proposedStatus)
            {
                pair.CandidateStatus = proposedStatus;
                pair.CandidateCount = 1;
            }
            else
            {
                pair.CandidateCount++;
            }

            if (pair.CandidateCount >= 2)
            {
                pair.Status = proposedStatus;
                pair.CandidateCount = 0;

                WriteLog(
                    "GROUP STATUS CHANGE | PAIR: " +
                    key +
                    " | STATUS: " +
                    pair.Status +
                    " | DISTANCE: " +
                    distance.ToString("0.0") +
                    "m | MOVEMENT SIMILARITY: " +
                    similarity.ToString("0.00"));
            }
        }

        if ((DateTime.UtcNow -
             pair.LastReport).TotalSeconds >= 15)
        {
            WriteLog(
                "GROUP MOVEMENT REPORT | PAIR: " +
                key +
                " | STATUS: " +
                pair.Status +
                " | DISTANCE: " +
                pair.SmoothedDistance.ToString("0.0") +
                "m | DIRECTION SIMILARITY: " +
                similarity.ToString("0.00"));

            pair.LastReport = DateTime.UtcNow;
        }
    }

    // ==========================================
    // FULL OFFICER INTELLIGENCE SCAN
    // ==========================================

    private void ScanOfficers(Ped player)
    {
        try
        {
            Ped[] nearby =
                World.GetNearbyPeds(player, 60f);

            List<Ped> visibleOfficers =
                new List<Ped>();

            HashSet<int> detected =
                new HashSet<int>();

            int total = 0;
            int combatCount = 0;
            int shootingCount = 0;
            int armedCount = 0;
            int vehicleCount = 0;
            int walkingCount = 0;
            int stationaryCount = 0;
            int groupedCount = 0;

            foreach (Ped officer in nearby)
            {
                if (officer == null ||
                    !officer.Exists())
                    continue;

                if (officer.PedType != PedType.Cop)
                    continue;

                visibleOfficers.Add(officer);
            }

            foreach (Ped officer in visibleOfficers)
            {
                int handle = officer.Handle;

                detected.Add(handle);
                total++;

                bool combat = Function.Call<bool>(
                    Hash.IS_PED_IN_COMBAT,
                    handle,
                    0);

                bool shooting = Function.Call<bool>(
                    Hash.IS_PED_SHOOTING,
                    handle);

                bool armed = Function.Call<bool>(
                    Hash.IS_PED_ARMED,
                    handle,
                    7);

                bool inVehicle = Function.Call<bool>(
                    Hash.IS_PED_IN_ANY_VEHICLE,
                    handle,
                    false);

                float speed = Function.Call<float>(
                    Hash.GET_ENTITY_SPEED,
                    handle);

                if (combat)
                    combatCount++;

                if (shooting)
                    shootingCount++;

                if (armed)
                    armedCount++;

                string state;

                if (shooting)
                {
                    state = "SHOOTING";
                }
                else if (combat)
                {
                    state = "COMBAT";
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

                int nearbyOfficers = 0;

                foreach (Ped other in visibleOfficers)
                {
                    if (other.Handle == handle)
                        continue;

                    if (officer.Position.DistanceTo(
                        other.Position) <= 10f)
                    {
                        nearbyOfficers++;
                    }
                }

                int nearbyCivilians = 0;

                Ped[] localPeople =
                    World.GetNearbyPeds(officer, 10f);

                foreach (Ped person in localPeople)
                {
                    if (person == null ||
                        !person.Exists())
                        continue;

                    if (person.Handle == handle)
                        continue;

                    if (person.PedType != PedType.Cop)
                        nearbyCivilians++;
                }

                if (nearbyOfficers > 0)
                    groupedCount++;

                string context =
                    "OFFICERS: " +
                    nearbyOfficers +
                    " | OTHER PEDS: " +
                    nearbyCivilians;

                OfficerRecord record;

                if (!officers.TryGetValue(
                    handle,
                    out record))
                {
                    record = new OfficerRecord();

                    record.Handle = handle;
                    record.Entity = officer;
                    record.State = "";
                    record.Context = "";

                    record.Armed = armed;
                    record.InCombat = combat;
                    record.Shooting = shooting;

                    record.TargetHandle = 0;
                    record.TargetClass = "NO IDENTIFIED TARGET";

                    record.LastSeen = DateTime.UtcNow;
                    record.LastReport = DateTime.MinValue;
                    record.LastStateChange = DateTime.UtcNow;
                    record.LastTargetReport = DateTime.MinValue;

                    officers[handle] = record;

                    WriteLog(
                        "NEW OFFICER TRACKED | ID: " +
                        handle);

                    if (shooting)
                    {
                        rapidShootingEvents++;

                        WriteLog(
                            "RAPID THREAT ALERT" +
                            " | OFFICER: " + handle +
                            " | EVENT: ALREADY SHOOTING WHEN TRACKED");
                    }
                }

                record.Entity = officer;

                bool stateChanged =
                    record.State != state;

                bool contextChanged =
                    record.Context != context;

                bool weaponChanged =
                    record.Armed != armed;

                bool combatChanged =
                    record.InCombat != combat;

                record.LastSeen = DateTime.UtcNow;

                if (stateChanged)
                {
                    record.LastStateChange =
                        DateTime.UtcNow;

                    WriteLog(
                        "BEHAVIOUR CHANGE | ID: " +
                        handle +
                        " | NEW STATE: " +
                        state);
                }

                if (weaponChanged)
                {
                    WriteLog(
                        "WEAPON STATE CHANGE | ID: " +
                        handle +
                        " | WEAPON EQUIPPED: " +
                        armed);
                }

                if (combatChanged)
                {
                    WriteLog(
                        "COMBAT STATE CHANGE | ID: " +
                        handle +
                        " | IN COMBAT: " +
                        combat);
                }

                if (stateChanged ||
                    contextChanged ||
                    weaponChanged ||
                    combatChanged ||
                    (DateTime.UtcNow -
                     record.LastReport).TotalSeconds >= 15)
                {
                    float playerDistance =
                        officer.Position.DistanceTo(
                            player.Position);

                    double duration =
                        (DateTime.UtcNow -
                         record.LastStateChange).TotalSeconds;

                    WriteLog(
                        "OFFICER ID: " +
                        handle +
                        " | STATE: " +
                        state +
                        " | PLAYER DISTANCE: " +
                        playerDistance.ToString("0.0") +
                        "m | WEAPON EQUIPPED: " +
                        armed +
                        " | IN COMBAT: " +
                        combat +
                        " | SHOOTING: " +
                        shooting +
                        " | SPEED: " +
                        speed.ToString("0.0") +
                        " | CONTEXT: " +
                        context +
                        " | STATE DURATION: " +
                        duration.ToString("0") +
                        "s");

                    record.State = state;
                    record.Context = context;
                    record.Armed = armed;
                    record.InCombat = combat;
                    record.LastReport = DateTime.UtcNow;
                }

                // PHASE 1I TARGET INTELLIGENCE
                UpdateTargetIntelligence(
                    record,
                    player,
                    combat,
                    shooting);
            }

            // Officer pair tracking.
            HashSet<string> seenPairs =
                new HashSet<string>();

            for (int i = 0;
                 i < visibleOfficers.Count;
                 i++)
            {
                for (int j = i + 1;
                     j < visibleOfficers.Count;
                     j++)
                {
                    Ped first = visibleOfficers[i];
                    Ped second = visibleOfficers[j];

                    float distance =
                        first.Position.DistanceTo(
                            second.Position);

                    int low = Math.Min(
                        first.Handle,
                        second.Handle);

                    int high = Math.Max(
                        first.Handle,
                        second.Handle);

                    string key =
                        low + "_" + high;

                    if (distance > 14f &&
                        !pairs.ContainsKey(key))
                        continue;

                    if (distance <= 14f)
                        seenPairs.Add(key);

                    UpdatePair(
                        key,
                        first,
                        second,
                        distance);
                }
            }

            // Remove officers no longer detected.
            List<int> lostOfficers =
                new List<int>();

            foreach (KeyValuePair<int, OfficerRecord> entry
                in officers)
            {
                if (!detected.Contains(entry.Key) &&
                    (DateTime.UtcNow -
                     entry.Value.LastSeen).TotalSeconds > 12)
                {
                    lostOfficers.Add(entry.Key);
                }
            }

            foreach (int id in lostOfficers)
            {
                WriteLog(
                    "OFFICER NO LONGER TRACKED | ID: " +
                    id);

                officers.Remove(id);
            }

            // Remove stale pairs.
            List<string> lostPairs =
                new List<string>();

            foreach (KeyValuePair<string, PairRecord> entry
                in pairs)
            {
                if (!seenPairs.Contains(entry.Key) &&
                    (DateTime.UtcNow -
                     entry.Value.LastSeen).TotalSeconds > 9)
                {
                    lostPairs.Add(entry.Key);
                }
            }

            foreach (string key in lostPairs)
            {
                WriteLog(
                    "OFFICER GROUP TRACKING ENDED | PAIR: " +
                    key);

                pairs.Remove(key);
            }

            WriteLog(
                "PHASE 1I SCAN SUMMARY" +
                " | Officers: " + total +
                " | Combat: " + combatCount +
                " | Shooting: " + shootingCount +
                " | Armed: " + armedCount +
                " | Vehicles: " + vehicleCount +
                " | Walking: " + walkingCount +
                " | Stationary: " + stationaryCount +
                " | Grouped Officers: " + groupedCount +
                " | Active Pairs: " + pairs.Count);
        }
        catch (Exception ex)
        {
            WriteLog(
                "THREAT INTELLIGENCE ERROR: " +
                ex.Message);
        }
    }

    // ==========================================
    // LOGGING
    // ==========================================

    private void WriteLog(string message)
    {
        try
        {
            if (string.IsNullOrEmpty(logPath))
                return;

            File.AppendAllText(
                logPath,
                DateTime.Now.ToString("HH:mm:ss") +
                " | " +
                message +
                Environment.NewLine);
        }
        catch { }
    }
}
