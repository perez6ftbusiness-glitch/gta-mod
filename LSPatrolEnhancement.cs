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

        public DateTime LastCommand;
        public DateTime LastThreatSeen;

        public int IncidentId;
        public int IncidentShootingEvents;

        public bool IsPrimary;
        public string Assignment;
    }

    private class SharedIncident
    {
        public int Id;
        public int TargetHandle;
        public string TargetClass;

        public int PrimaryOfficer;

        public HashSet<int> Officers =
            new HashSet<int>();

        public string ThreatLevel;

        public DateTime StartTime;
        public DateTime LastThreatSeen;
        public DateTime LastReport;

        public int ShootingEvents;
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

    private Dictionary<int, SharedIncident> incidents =
        new Dictionary<int, SharedIncident>();

    private Dictionary<string, PairRecord> pairs =
        new Dictionary<string, PairRecord>();

    private string logPath;
    private bool initialized;

    private DateTime nextScan = DateTime.MinValue;
    private DateTime nextFastScan = DateTime.MinValue;
    private DateTime nextMonitorReport = DateTime.MinValue;
    private DateTime nextBehaviourUpdate = DateTime.MinValue;

    private int rapidChecks;
    private int rapidShootingEvents;
    private int rapidErrors;

    private int targetChecks;
    private int targetIdentified;
    private int targetErrors;

    private int nextIncidentId = 1;

    private int incidentsCreated;
    private int incidentsResolved;
    private int officersAssigned;
    private int reinforcementsJoined;

    private int behaviourCommands;
    private int behaviourErrors;

    private int incidentsMerged;

    private const ulong COMBAT_TARGET_NATIVE =
        0x32C27A11307B01CCUL;

    private const double INCIDENT_RESOLUTION_DELAY = 8.0;

    private const float OFFICER_SCAN_DISTANCE = 60f;
    private const float SUPPORT_DISTANCE = 45f;

    private const double COMMAND_COOLDOWN = 5.0;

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

            WriteLog("PHASE 2 ACTIVE POLICE AI INITIALIZED");
            WriteLog("PHASE 1K.1 INTELLIGENCE PRESERVED");
            WriteLog("RAPID GUNFIRE MONITOR ONLINE");
            WriteLog("COMBAT TARGET INTELLIGENCE ONLINE");
            WriteLog("SHARED INCIDENT COORDINATION ONLINE");
            WriteLog("INCIDENT MERGING INTELLIGENCE ONLINE");
            WriteLog("ACTIVE OFFICER BEHAVIOUR ONLINE");
            WriteLog("SUPPORT UNIT ASSIGNMENT ONLINE");
            WriteLog("THREAT-BASED ENGAGEMENT ONLINE");
        }
        catch { }

        Tick += OnTick;
    }

    // ==========================================
    // MAIN UPDATE
    // ==========================================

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
                "~b~[LSPatrol Enhancement]~s~ Phase 2 Active AI online.",
                true);
        }

        DateTime now = DateTime.UtcNow;

        if (now >= nextFastScan)
        {
            nextFastScan = now.AddMilliseconds(100);
            FastShootingScan();
        }

        if (now >= nextScan)
        {
            nextScan = now.AddSeconds(3);

            ScanOfficers(player);
            MaintainIncidents();
        }

        if (now >= nextBehaviourUpdate)
        {
            nextBehaviourUpdate = now.AddSeconds(1);

            UpdateActivePoliceBehaviour(player);
        }

        if (now >= nextMonitorReport)
        {
            nextMonitorReport = now.AddSeconds(15);

            WriteLog(
                "PHASE 2 MONITOR STATISTICS" +
                " | SHOOTING CHECKS: " + rapidChecks +
                " | SHOOTING EVENTS: " + rapidShootingEvents +
                " | SHOOTING ERRORS: " + rapidErrors +
                " | TARGET CHECKS: " + targetChecks +
                " | TARGETS IDENTIFIED: " + targetIdentified +
                " | TARGET ERRORS: " + targetErrors +
                " | INCIDENTS CREATED: " + incidentsCreated +
                " | INCIDENTS MERGED: " + incidentsMerged +
                " | INCIDENTS RESOLVED: " + incidentsResolved +
                " | OFFICERS ASSIGNED: " + officersAssigned +
                " | REINFORCEMENTS: " + reinforcementsJoined +
                " | BEHAVIOUR COMMANDS: " + behaviourCommands +
                " | BEHAVIOUR ERRORS: " + behaviourErrors +
                " | ACTIVE INCIDENTS: " + incidents.Count +
                " | TRACKED OFFICERS: " + officers.Count);

            rapidChecks = 0;
            rapidShootingEvents = 0;
            rapidErrors = 0;

            targetChecks = 0;
            targetIdentified = 0;
            targetErrors = 0;

            incidentsCreated = 0;
            incidentsMerged = 0;
            incidentsResolved = 0;
            officersAssigned = 0;
            reinforcementsJoined = 0;

            behaviourCommands = 0;
            behaviourErrors = 0;
        }
    }

    // ==========================================
    // RAPID SHOOTING MONITOR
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
                            record.IncidentShootingEvents++;

                            WriteLog(
                                "RAPID THREAT ALERT | OFFICER: " +
                                record.Handle +
                                " | EVENT: SHOOTING STARTED");

                            UpdateIncident(record);
                            RecordIncidentShootingEvent(record);
                        }
                        else
                        {
                            WriteLog(
                                "SHOOTING EVENT ENDED | OFFICER: " +
                                record.Handle);

                            UpdateIncident(record);
                        }
                    }
                }
                catch (Exception ex)
                {
                    rapidErrors++;

                    WriteLog(
                        "SHOOTING CHECK ERROR | OFFICER: " +
                        record.Handle +
                        " | ERROR: " + ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            rapidErrors++;
            WriteLog("FAST MONITOR ERROR: " + ex.Message);
        }
    }

    // ==========================================
    // COMBAT TARGET INTELLIGENCE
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
                return "INVALID TARGET";

            targetHandle = result;

            if (result == playerHandle)
            {
                targetIdentified++;
                return "PLAYER";
            }

            if (Function.Call<bool>(
                Hash.IS_ENTITY_A_PED,
                result))
            {
                PedType type = Function.Call<PedType>(
                    Hash.GET_PED_TYPE,
                    result);

                targetIdentified++;

                if (type == PedType.Cop)
                    return "POLICE OFFICER";

                return "NON-POLICE PED";
            }

            if (Function.Call<bool>(
                Hash.IS_ENTITY_A_VEHICLE,
                result))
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
                "TARGET NATIVE ERROR | OFFICER: " +
                officerHandle +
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
            if (!combat && !shooting)
            {
                if (record.TargetHandle != 0 ||
                    record.TargetClass != "NO IDENTIFIED TARGET")
                {
                    record.TargetHandle = 0;
                    record.TargetClass = "NO IDENTIFIED TARGET";

                    WriteLog(
                        "COMBAT TARGET CLEARED | OFFICER: " +
                        record.Handle);
                }

                return;
            }

            int targetHandle;

            string targetClass = IdentifyCombatTarget(
                record.Handle,
                player.Handle,
                out targetHandle);

            if (record.TargetHandle != targetHandle ||
                record.TargetClass != targetClass)
            {
                record.TargetHandle = targetHandle;
                record.TargetClass = targetClass;

                WriteLog(
                    "COMBAT TARGET CHANGE" +
                    " | OFFICER: " + record.Handle +
                    " | TARGET ID: " + targetHandle +
                    " | TARGET CLASS: " + targetClass);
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
                "TARGET INTELLIGENCE ERROR: " +
                ex.Message);
        }
    }

    // ==========================================
    // THREAT ASSESSMENT
    // ==========================================

    private string AssessThreat(OfficerRecord record)
    {
        if (record.Shooting)
            return "CRITICAL";

        if (record.InCombat)
        {
            if (record.TargetClass == "PLAYER" ||
                record.TargetClass == "POLICE OFFICER")
                return "HIGH";

            return "CAUTION";
        }

        return "NORMAL";
    }

    private int ThreatRank(string threat)
    {
        if (threat == "CRITICAL") return 3;
        if (threat == "HIGH") return 2;
        if (threat == "CAUTION") return 1;

        return 0;
    }

    // ==========================================
    // SHARED INCIDENT COORDINATION
    // ==========================================

    private void UpdateIncident(OfficerRecord record)
    {
        try
        {
            bool activeThreat =
                record.InCombat || record.Shooting;

            DateTime now = DateTime.UtcNow;

            if (activeThreat)
            {
                record.LastThreatSeen = now;

                SharedIncident incident =
                    FindSharedIncident(record);

                if (incident == null)
                    incident = CreateSharedIncident(record);

                AssignOfficer(record, incident);

                incident.LastThreatSeen = now;

                if (record.TargetHandle != 0)
                {
                    incident.TargetHandle =
                        record.TargetHandle;

                    incident.TargetClass =
                        record.TargetClass;

                    // NEW:
                    // Once a previously unknown target becomes
                    // identifiable, merge all incidents involving
                    // that exact target.

                    incident = MergeMatchingIncidents(incident);

                    // Ensure this officer now references the
                    // surviving incident.

                    AssignOfficer(record, incident);
                }

                ReassessSharedThreat(incident);
                return;
            }

            if (record.IncidentId != 0)
            {
                SharedIncident incident;

                if (incidents.TryGetValue(
                    record.IncidentId,
                    out incident))
                {
                    double inactive =
                        (now - record.LastThreatSeen).TotalSeconds;

                    if (inactive >= INCIDENT_RESOLUTION_DELAY)
                    {
                        incident.Officers.Remove(record.Handle);

                        WriteLog(
                            "OFFICER RELEASED FROM INCIDENT" +
                            " | INCIDENT: " + incident.Id +
                            " | OFFICER: " + record.Handle);

                        record.IncidentId = 0;
                        record.Assignment = "AVAILABLE";
                        record.IsPrimary = false;

                        ReassessSharedThreat(incident);
                    }
                }
                else
                {
                    record.IncidentId = 0;
                }
            }
        }
        catch (Exception ex)
        {
            WriteLog(
                "SHARED INCIDENT ERROR | OFFICER: " +
                record.Handle +
                " | ERROR: " + ex.Message);
        }
    }

    private void RecordIncidentShootingEvent(
        OfficerRecord record)
    {
        if (record.IncidentId == 0)
            return;

        SharedIncident incident;

        if (incidents.TryGetValue(
            record.IncidentId,
            out incident))
        {
            incident.ShootingEvents++;

            WriteLog(
                "INCIDENT SHOOTING EVENT RECORDED" +
                " | INCIDENT: " + incident.Id +
                " | OFFICER: " + record.Handle +
                " | TOTAL SHOOTING EVENTS: " +
                incident.ShootingEvents);
        }
    }

    private SharedIncident FindSharedIncident(
        OfficerRecord record)
    {
        if (record.IncidentId != 0)
        {
            SharedIncident current;

            if (incidents.TryGetValue(
                record.IncidentId,
                out current))
            {
                if (record.TargetHandle == 0 ||
                    current.TargetHandle == 0 ||
                    current.TargetHandle == record.TargetHandle)
                    return current;
            }
        }

        if (record.TargetHandle == 0)
            return null;

        foreach (SharedIncident incident in incidents.Values)
        {
            if (incident.TargetHandle == record.TargetHandle &&
                incident.Officers.Count > 0)
                return incident;
        }

        return null;
    }

    // ==========================================
    // NEW: DUPLICATE INCIDENT MERGING
    // ==========================================

    private SharedIncident MergeMatchingIncidents(
        SharedIncident source)
    {
        if (source == null || source.TargetHandle == 0)
            return source;

        List<SharedIncident> matches =
            new List<SharedIncident>();

        foreach (SharedIncident incident in incidents.Values)
        {
            if (incident.Id == source.Id)
                continue;

            if (incident.TargetHandle != 0 &&
                incident.TargetHandle == source.TargetHandle)
            {
                matches.Add(incident);
            }
        }

        if (matches.Count == 0)
            return source;

        matches.Add(source);

        // Preserve the oldest incident as the canonical incident.
        matches.Sort(delegate(
            SharedIncident a,
            SharedIncident b)
        {
            int comparison =
                a.StartTime.CompareTo(b.StartTime);

            if (comparison != 0)
                return comparison;

            return a.Id.CompareTo(b.Id);
        });

        SharedIncident canonical = matches[0];

        for (int i = 1; i < matches.Count; i++)
        {
            SharedIncident duplicate = matches[i];

            if (!incidents.ContainsKey(duplicate.Id))
                continue;

            MergeIncidentInto(canonical, duplicate);
        }

        return canonical;
    }

    private void MergeIncidentInto(
        SharedIncident canonical,
        SharedIncident duplicate)
    {
        if (canonical == null || duplicate == null)
            return;

        if (canonical.Id == duplicate.Id)
            return;

        int previousOfficerCount =
            canonical.Officers.Count;

        // Preserve the strongest threat level.

        if (ThreatRank(duplicate.ThreatLevel) >
            ThreatRank(canonical.ThreatLevel))
        {
            canonical.ThreatLevel =
                duplicate.ThreatLevel;
        }

        // Preserve the earliest start time.

        if (duplicate.StartTime < canonical.StartTime)
            canonical.StartTime = duplicate.StartTime;

        // Preserve the most recent threat activity.

        if (duplicate.LastThreatSeen >
            canonical.LastThreatSeen)
        {
            canonical.LastThreatSeen =
                duplicate.LastThreatSeen;
        }

        // Preserve the most complete target information.

        if (canonical.TargetHandle == 0 &&
            duplicate.TargetHandle != 0)
        {
            canonical.TargetHandle =
                duplicate.TargetHandle;

            canonical.TargetClass =
                duplicate.TargetClass;
        }

        // Combine shooting-event totals exactly once.

        canonical.ShootingEvents +=
            duplicate.ShootingEvents;

        // Transfer all officers.

        foreach (int handle in duplicate.Officers)
        {
            canonical.Officers.Add(handle);

            OfficerRecord record;

            if (officers.TryGetValue(handle, out record))
            {
                record.IncidentId = canonical.Id;

                record.IsPrimary =
                    handle == canonical.PrimaryOfficer;

                record.Assignment = record.IsPrimary
                    ? "PRIMARY UNIT"
                    : "SUPPORT UNIT";
            }
        }

        // Ensure the surviving primary officer belongs
        // to the canonical incident.

        if (canonical.PrimaryOfficer == 0 ||
            !canonical.Officers.Contains(
                canonical.PrimaryOfficer))
        {
            if (duplicate.PrimaryOfficer != 0 &&
                canonical.Officers.Contains(
                    duplicate.PrimaryOfficer))
            {
                canonical.PrimaryOfficer =
                    duplicate.PrimaryOfficer;
            }
        }

        // Correct assignments after primary selection.

        foreach (int handle in canonical.Officers)
        {
            OfficerRecord record;

            if (!officers.TryGetValue(handle, out record))
                continue;

            record.IncidentId = canonical.Id;

            record.IsPrimary =
                handle == canonical.PrimaryOfficer;

            record.Assignment = record.IsPrimary
                ? "PRIMARY UNIT"
                : "SUPPORT UNIT";
        }

        // Remove the duplicate incident.

        incidents.Remove(duplicate.Id);

        incidentsMerged++;

        WriteLog(
            "DUPLICATE INCIDENT MERGED" +
            " | SURVIVING INCIDENT: " + canonical.Id +
            " | REMOVED INCIDENT: " + duplicate.Id +
            " | TARGET: " + canonical.TargetHandle +
            " | TARGET CLASS: " + canonical.TargetClass +
            " | OFFICERS BEFORE: " + previousOfficerCount +
            " | OFFICERS AFTER: " +
            canonical.Officers.Count +
            " | COMBINED SHOOTING EVENTS: " +
            canonical.ShootingEvents);

        WriteLog(
            "INCIDENT ASSIGNMENTS RECONCILED" +
            " | CANONICAL INCIDENT: " + canonical.Id);
    }

    private SharedIncident CreateSharedIncident(
        OfficerRecord record)
    {
        SharedIncident incident = new SharedIncident();

        incident.Id = nextIncidentId++;
        incident.TargetHandle = record.TargetHandle;
        incident.TargetClass = record.TargetClass;
        incident.PrimaryOfficer = record.Handle;

        incident.ThreatLevel = AssessThreat(record);

        incident.StartTime = DateTime.UtcNow;
        incident.LastThreatSeen = DateTime.UtcNow;
        incident.LastReport = DateTime.MinValue;

        incidents[incident.Id] = incident;

        incidentsCreated++;

        WriteLog(
            "SHARED POLICE INCIDENT CREATED" +
            " | INCIDENT: " + incident.Id +
            " | PRIMARY OFFICER: " + incident.PrimaryOfficer +
            " | TARGET: " + incident.TargetHandle +
            " | TARGET CLASS: " + incident.TargetClass +
            " | THREAT: " + incident.ThreatLevel);

        return incident;
    }

    private void AssignOfficer(
        OfficerRecord record,
        SharedIncident incident)
    {
        if (record.IncidentId == incident.Id)
        {
            incident.Officers.Add(record.Handle);

            record.IsPrimary =
                record.Handle == incident.PrimaryOfficer;

            record.Assignment = record.IsPrimary
                ? "PRIMARY UNIT"
                : "SUPPORT UNIT";

            return;
        }

        if (record.IncidentId != 0)
        {
            SharedIncident previous;

            if (incidents.TryGetValue(
                record.IncidentId,
                out previous))
            {
                previous.Officers.Remove(record.Handle);
                ReassessSharedThreat(previous);
            }
        }

        bool alreadyAssigned =
            incident.Officers.Contains(record.Handle);

        incident.Officers.Add(record.Handle);
        record.IncidentId = incident.Id;

        record.IsPrimary =
            record.Handle == incident.PrimaryOfficer;

        record.Assignment = record.IsPrimary
            ? "PRIMARY UNIT"
            : "SUPPORT UNIT";

        officersAssigned++;

        if (alreadyAssigned)
            return;

        if (!record.IsPrimary)
        {
            reinforcementsJoined++;

            WriteLog(
                "POLICE REINFORCEMENT JOINED" +
                " | INCIDENT: " + incident.Id +
                " | SUPPORTING OFFICER: " + record.Handle);
        }
        else
        {
            WriteLog(
                "PRIMARY OFFICER ASSIGNED" +
                " | INCIDENT: " + incident.Id +
                " | OFFICER: " + record.Handle);
        }

        WriteLog(
            "INCIDENT OFFICER COUNT" +
            " | INCIDENT: " + incident.Id +
            " | ASSIGNED OFFICERS: " +
            incident.Officers.Count);
    }

    private void ReassessSharedThreat(
        SharedIncident incident)
    {
        if (incident == null)
            return;

        int highestRank = 0;
        string highestThreat = "NORMAL";

        List<int> inactive = new List<int>();

        foreach (int handle in incident.Officers)
        {
            OfficerRecord record;

            if (!officers.TryGetValue(handle, out record))
            {
                inactive.Add(handle);
                continue;
            }

            if (!record.InCombat && !record.Shooting)
                continue;

            string threat = AssessThreat(record);
            int rank = ThreatRank(threat);

            if (rank > highestRank)
            {
                highestRank = rank;
                highestThreat = threat;
            }
        }

        foreach (int handle in inactive)
            incident.Officers.Remove(handle);

        if (incident.ThreatLevel != highestThreat)
        {
            string previous = incident.ThreatLevel;
            incident.ThreatLevel = highestThreat;

            WriteLog(
                "SHARED INCIDENT THREAT TRANSITION" +
                " | INCIDENT: " + incident.Id +
                " | FROM: " + previous +
                " | TO: " + highestThreat);
        }
    }

    // ==========================================
    // ACTIVE POLICE BEHAVIOUR
    // ==========================================

    private void UpdateActivePoliceBehaviour(Ped player)
    {
        try
        {
            List<SharedIncident> snapshot =
                new List<SharedIncident>(incidents.Values);

            foreach (SharedIncident incident in snapshot)
            {
                if (incident.TargetClass != "PLAYER")
                    continue;

                if (incident.TargetHandle != player.Handle)
                    continue;

                if (!player.Exists() || player.IsDead)
                    continue;

                if (incident.ThreatLevel != "HIGH" &&
                    incident.ThreatLevel != "CRITICAL")
                    continue;

                UpdateIncidentOfficers(incident, player);
            }
        }
        catch (Exception ex)
        {
            behaviourErrors++;

            WriteLog(
                "ACTIVE POLICE AI ERROR: " +
                ex.Message);
        }
    }

    private void UpdateIncidentOfficers(
        SharedIncident incident,
        Ped player)
    {
        List<int> members =
            new List<int>(incident.Officers);

        foreach (int handle in members)
        {
            OfficerRecord record;

            if (!officers.TryGetValue(handle, out record))
                continue;

            try
            {
                if (record.Entity == null ||
                    !record.Entity.Exists())
                    continue;

                if (record.Entity.Handle != handle)
                    continue;

                if (record.TargetClass != "PLAYER")
                    continue;

                if (record.TargetHandle != player.Handle)
                    continue;

                if (!record.InCombat && !record.Shooting)
                    continue;

                if (record.Entity.IsDead)
                    continue;

                if (record.Entity.Position.DistanceTo(
                    player.Position) > SUPPORT_DISTANCE)
                    continue;

                if ((DateTime.UtcNow -
                    record.LastCommand).TotalSeconds <
                    COMMAND_COOLDOWN)
                    continue;

                if (record.Handle == incident.PrimaryOfficer)
                    continue;

                IssueSupportEngagement(record, player, incident);
            }
            catch (Exception ex)
            {
                behaviourErrors++;

                WriteLog(
                    "OFFICER BEHAVIOUR ERROR" +
                    " | OFFICER: " + handle +
                    " | ERROR: " + ex.Message);
            }
        }
    }

    private void IssueSupportEngagement(
        OfficerRecord record,
        Ped player,
        SharedIncident incident)
    {
        if (record.Entity == null ||
            !record.Entity.Exists())
            return;

        if (record.TargetHandle != player.Handle ||
            record.TargetClass != "PLAYER")
            return;

        if (!record.InCombat && !record.Shooting)
            return;

        Function.Call(
            Hash.TASK_COMBAT_PED,
            record.Handle,
            player.Handle,
            0,
            16);

        Function.Call(
            Hash.SET_PED_KEEP_TASK,
            record.Handle,
            true);

        record.LastCommand = DateTime.UtcNow;

        behaviourCommands++;

        WriteLog(
            "SUPPORT ENGAGEMENT COMMAND ISSUED" +
            " | INCIDENT: " + incident.Id +
            " | OFFICER: " + record.Handle +
            " | TARGET: PLAYER");
    }

    // ==========================================
    // INCIDENT MAINTENANCE
    // ==========================================

    private void MaintainIncidents()
    {
        try
        {
            List<int> resolved = new List<int>();

            foreach (SharedIncident incident in incidents.Values)
            {
                ReassessSharedThreat(incident);

                if (incident.Officers.Count == 0)
                {
                    if ((DateTime.UtcNow -
                        incident.LastThreatSeen).TotalSeconds >=
                        INCIDENT_RESOLUTION_DELAY)
                    {
                        resolved.Add(incident.Id);
                    }
                }
                else
                {
                    bool active = false;

                    foreach (int handle in incident.Officers)
                    {
                        OfficerRecord record;

                        if (officers.TryGetValue(handle, out record))
                        {
                            if (record.InCombat || record.Shooting)
                            {
                                active = true;
                                break;
                            }
                        }
                    }

                    if (!active &&
                        (DateTime.UtcNow -
                         incident.LastThreatSeen).TotalSeconds >=
                        INCIDENT_RESOLUTION_DELAY)
                    {
                        resolved.Add(incident.Id);
                    }
                }

                if ((DateTime.UtcNow -
                    incident.LastReport).TotalSeconds >= 15)
                {
                    WriteSharedIncidentReport(incident);
                    incident.LastReport = DateTime.UtcNow;
                }
            }

            foreach (int id in resolved)
                ResolveSharedIncident(id);
        }
        catch (Exception ex)
        {
            WriteLog(
                "INCIDENT MAINTENANCE ERROR: " +
                ex.Message);
        }
    }

    private void WriteSharedIncidentReport(
        SharedIncident incident)
    {
        double duration =
            (DateTime.UtcNow -
             incident.StartTime).TotalSeconds;

        WriteLog(
            "PHASE 2 CONSOLIDATED INCIDENT REPORT" +
            " | INCIDENT: " + incident.Id +
            " | PRIMARY OFFICER: " + incident.PrimaryOfficer +
            " | SUPPORTING OFFICERS: " +
            Math.Max(0, incident.Officers.Count - 1) +
            " | TOTAL OFFICERS: " +
            incident.Officers.Count +
            " | TARGET: " + incident.TargetHandle +
            " | TARGET CLASS: " + incident.TargetClass +
            " | THREAT: " + incident.ThreatLevel +
            " | SHOOTING EVENTS: " +
            incident.ShootingEvents +
            " | DURATION: " +
            duration.ToString("0") + "s");
    }

    private void ResolveSharedIncident(int id)
    {
        SharedIncident incident;

        if (!incidents.TryGetValue(id, out incident))
            return;

        double duration =
            (DateTime.UtcNow -
             incident.StartTime).TotalSeconds;

        WriteLog(
            "SHARED POLICE INCIDENT RESOLVED" +
            " | INCIDENT: " + incident.Id +
            " | PRIMARY OFFICER: " +
            incident.PrimaryOfficer +
            " | TOTAL OFFICERS: " +
            incident.Officers.Count +
            " | FINAL THREAT: " +
            incident.ThreatLevel +
            " | TARGET: " +
            incident.TargetHandle +
            " | SHOOTING EVENTS: " +
            incident.ShootingEvents +
            " | DURATION: " +
            duration.ToString("0") + "s");

        foreach (int handle in incident.Officers)
        {
            OfficerRecord record;

            if (officers.TryGetValue(handle, out record))
            {
                if (record.IncidentId == id)
                {
                    record.IncidentId = 0;
                    record.Assignment = "AVAILABLE";
                    record.IsPrimary = false;
                }
            }
        }

        incidents.Remove(id);
        incidentsResolved++;
    }

    // ==========================================
    // MOVEMENT INTELLIGENCE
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
                a.X * a.X + a.Y * a.Y + a.Z * a.Z);

            float lengthB = (float)Math.Sqrt(
                b.X * b.X + b.Y * b.Y + b.Z * b.Z);

            if (lengthA < 0.8f || lengthB < 0.8f)
                return 0f;

            float dot =
                (a.X * b.X +
                 a.Y * b.Y +
                 a.Z * b.Z) /
                (lengthA * lengthB);

            return Math.Max(-1f, Math.Min(1f, dot));
        }
        catch
        {
            return 0f;
        }
    }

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

                WriteLog(
                    "GROUP STATUS CHANGE | PAIR: " +
                    key + " | STATUS: SEPARATED");
            }

            return;
        }

        pair.LastSeen = DateTime.UtcNow;

        float previous = pair.SmoothedDistance;

        pair.SmoothedDistance =
            previous * 0.65f + distance * 0.35f;

        float change =
            pair.SmoothedDistance - previous;

        float similarity = GetMovementSimilarity(
            first.Handle,
            second.Handle);

        float speedA = Function.Call<float>(
            Hash.GET_ENTITY_SPEED,
            first.Handle);

        float speedB = Function.Call<float>(
            Hash.GET_ENTITY_SPEED,
            second.Handle);

        string proposed;

        if (speedA > 0.8f &&
            speedB > 0.8f &&
            similarity >= 0.65f)
            proposed = "MOVING TOGETHER";
        else if (speedA > 0.8f &&
                 speedB > 0.8f &&
                 similarity <= -0.20f)
            proposed = "SEPARATING";
        else if (change > 0.45f)
            proposed = "SEPARATING";
        else if (change < -0.45f)
            proposed = "APPROACHING";
        else if (distance <= 10f)
            proposed = "GROUPED";
        else
            proposed = "SEPARATING";

        if (proposed == pair.Status)
        {
            pair.CandidateStatus = proposed;
            pair.CandidateCount = 0;
        }
        else
        {
            if (pair.CandidateStatus != proposed)
            {
                pair.CandidateStatus = proposed;
                pair.CandidateCount = 1;
            }
            else
            {
                pair.CandidateCount++;
            }

            if (pair.CandidateCount >= 2)
            {
                pair.Status = proposed;
                pair.CandidateCount = 0;

                WriteLog(
                    "GROUP STATUS CHANGE" +
                    " | PAIR: " + key +
                    " | STATUS: " + proposed +
                    " | DISTANCE: " +
                    distance.ToString("0.0") + "m");
            }
        }

        if ((DateTime.UtcNow -
            pair.LastReport).TotalSeconds >= 15)
        {
            WriteLog(
                "GROUP MOVEMENT REPORT" +
                " | PAIR: " + key +
                " | STATUS: " + pair.Status +
                " | DISTANCE: " +
                pair.SmoothedDistance.ToString("0.0") +
                "m | SIMILARITY: " +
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
                World.GetNearbyPeds(player, OFFICER_SCAN_DISTANCE);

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
                if (officer == null || !officer.Exists())
                    continue;

                if (officer.PedType == PedType.Cop)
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

                if (combat) combatCount++;
                if (shooting) shootingCount++;
                if (armed) armedCount++;

                string state;

                if (shooting)
                    state = "SHOOTING";
                else if (combat)
                    state = "COMBAT";
                else if (inVehicle)
                {
                    state = speed > 2f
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
                        nearbyOfficers++;
                }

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

                bool newlyTracked = false;

                if (!officers.TryGetValue(handle, out record))
                {
                    newlyTracked = true;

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
                    record.LastCommand = DateTime.MinValue;
                    record.LastThreatSeen = DateTime.MinValue;

                    record.IncidentId = 0;
                    record.IncidentShootingEvents = 0;

                    record.Assignment = "AVAILABLE";

                    officers[handle] = record;

                    WriteLog(
                        "NEW OFFICER TRACKED | ID: " + handle);

                    if (shooting)
                    {
                        rapidShootingEvents++;

                        record.IncidentShootingEvents++;

                        WriteLog(
                            "OFFICER ALREADY SHOOTING WHEN TRACKED" +
                            " | OFFICER: " + handle);
                    }
                }

                record.Entity = officer;
                record.LastSeen = DateTime.UtcNow;

                bool stateChanged = record.State != state;
                bool contextChanged = record.Context != context;
                bool weaponChanged = record.Armed != armed;
                bool combatChanged = record.InCombat != combat;

                if (stateChanged)
                {
                    record.LastStateChange = DateTime.UtcNow;

                    WriteLog(
                        "BEHAVIOUR CHANGE | OFFICER: " +
                        handle + " | STATE: " + state);
                }

                if (weaponChanged)
                {
                    WriteLog(
                        "WEAPON STATE CHANGE | OFFICER: " +
                        handle + " | EQUIPPED: " + armed);
                }

                if (combatChanged)
                {
                    WriteLog(
                        "COMBAT STATE CHANGE | OFFICER: " +
                        handle + " | COMBAT: " + combat);
                }

                if (stateChanged ||
                    contextChanged ||
                    weaponChanged ||
                    combatChanged ||
                    (DateTime.UtcNow -
                     record.LastReport).TotalSeconds >= 15)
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
                        playerDistance.ToString("0.0") +
                        "m | WEAPON EQUIPPED: " + armed +
                        " | IN COMBAT: " + combat +
                        " | SHOOTING: " + shooting +
                        " | SPEED: " + speed.ToString("0.0") +
                        " | CONTEXT: " + context +
                        " | ASSIGNMENT: " + record.Assignment +
                        " | STATE DURATION: " +
                        duration.ToString("0") + "s");

                    record.State = state;
                    record.Context = context;
                    record.Armed = armed;
                    record.LastReport = DateTime.UtcNow;
                }

                record.InCombat = combat;

                UpdateTargetIntelligence(
                    record,
                    player,
                    combat,
                    shooting);

                UpdateIncident(record);

                if (newlyTracked && shooting)
                    RecordIncidentShootingEvent(record);
            }

            // Officer pair tracking.

            HashSet<string> seenPairs =
                new HashSet<string>();

            for (int i = 0; i < visibleOfficers.Count; i++)
            {
                for (int j = i + 1;
                     j < visibleOfficers.Count;
                     j++)
                {
                    Ped first = visibleOfficers[i];
                    Ped second = visibleOfficers[j];

                    float distance =
                        first.Position.DistanceTo(second.Position);

                    int low = Math.Min(
                        first.Handle,
                        second.Handle);

                    int high = Math.Max(
                        first.Handle,
                        second.Handle);

                    string key = low + "_" + high;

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

            // Remove officers not seen for 12 seconds.

            List<int> lostOfficers = new List<int>();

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
                OfficerRecord record;

                if (officers.TryGetValue(id, out record))
                {
                    if (record.IncidentId != 0)
                    {
                        SharedIncident incident;

                        if (incidents.TryGetValue(
                            record.IncidentId,
                            out incident))
                        {
                            incident.Officers.Remove(id);
                        }
                    }
                }

                WriteLog(
                    "OFFICER NO LONGER TRACKED | ID: " + id);

                officers.Remove(id);
            }

            // Remove stale pairs.

            List<string> lostPairs = new List<string>();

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
                "PHASE 2 INTELLIGENCE SUMMARY" +
                " | OFFICERS: " + total +
                " | COMBAT: " + combatCount +
                " | SHOOTING: " + shootingCount +
                " | ARMED: " + armedCount +
                " | VEHICLES: " + vehicleCount +
                " | WALKING: " + walkingCount +
                " | STATIONARY: " + stationaryCount +
                " | GROUPED OFFICERS: " + groupedCount +
                " | ACTIVE PAIRS: " + pairs.Count +
                " | SHARED INCIDENTS: " + incidents.Count);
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
