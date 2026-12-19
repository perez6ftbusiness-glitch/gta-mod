using System;
using System.IO;
using System.Collections.Generic;
using GTA;
using GTA.Native;
using GTA.Math;

public class LSPatrolEnhancement : Script
{
    // ==========================================
    // RECORDS
    // ==========================================

    private class OfficerRecord
    {
        public int Handle;
        public Ped Entity;

        public bool Armed;
        public bool InCombat;
        public bool Shooting;

        public int TargetHandle;
        public string TargetClass;

        public int IncidentId;
        public DateTime LastSeen;
        public DateTime LastCommand;
        public DateTime LastThreatSeen;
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
        public int ShootingEvents;
    }

    private class TrafficStop
    {
        public int Id;
        public int VehicleHandle;
        public int DriverHandle;
        public int OfficerHandle;

        public string State;
        public string StopType;

        public DateTime StartTime;
        public DateTime LastUpdate;
        public DateTime StateTime;

        public bool DriverFled;
        public bool CitationIssued;
        public bool LicenceChecked;
        public bool RegistrationChecked;
    }

    // ==========================================
    // STORAGE
    // ==========================================

    private Dictionary<int, OfficerRecord> officers =
        new Dictionary<int, OfficerRecord>();

    private Dictionary<int, SharedIncident> incidents =
        new Dictionary<int, SharedIncident>();

    private Dictionary<int, TrafficStop> trafficStops =
        new Dictionary<int, TrafficStop>();

    private string logPath;

    private DateTime nextOfficerScan = DateTime.MinValue;
    private DateTime nextFastScan = DateTime.MinValue;
    private DateTime nextBehaviourScan = DateTime.MinValue;
    private DateTime nextTrafficScan = DateTime.MinValue;
    private DateTime nextReport = DateTime.MinValue;

    private int nextIncidentId = 1;
    private int nextTrafficStopId = 1;

    private int shootingChecks;
    private int shootingEvents;
    private int behaviourCommands;
    private int trafficStopsCreated;
    private int trafficStopsCompleted;
    private int pursuitsDetected;
    private int trafficErrors;

    private const ulong COMBAT_TARGET_NATIVE =
        0x32C27A11307B01CCUL;

    private const float OFFICER_DISTANCE = 60f;
    private const float SUPPORT_DISTANCE = 45f;
    private const float TRAFFIC_DISTANCE = 90f;

    private const double INCIDENT_RELEASE = 8.0;
    private const double COMMAND_COOLDOWN = 5.0;

    // GTA police vehicle model names.
    private static readonly string[] PoliceVehicleModels =
    {
        "police",
        "police2",
        "police3",
        "police4",
        "policeb",
        "policeold1",
        "policeold2",
        "sheriff",
        "sheriff2",
        "fbi",
        "fbi2",
        "riot"
    };

    // ==========================================
    // INITIALIZATION
    // ==========================================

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

            WriteLog("INTEGRATED POLICE SYSTEM INITIALIZED");
            WriteLog("PHASE 1 POLICE INTELLIGENCE ONLINE");
            WriteLog("PHASE 2 ACTIVE POLICE AI ONLINE");
            WriteLog("SHARED INCIDENT COORDINATION ONLINE");
            WriteLog("SUPPORT OFFICER ASSIGNMENT ONLINE");
            WriteLog("PHASE 3 TRAFFIC ENFORCEMENT ONLINE");
            WriteLog("PLAYER TRAFFIC STOP MONITOR ONLINE");
            WriteLog("NPC TRAFFIC STOP MONITOR ONLINE");
            WriteLog("PURSUIT DETECTION ONLINE");
        }
        catch { }

        Tick += OnTick;
    }

    // ==========================================
    // MAIN TICK
    // ==========================================

    private void OnTick(object sender, EventArgs e)
    {
        Ped player = Game.Player.Character;

        if (player == null || !player.Exists())
            return;

        DateTime now = DateTime.UtcNow;

        if (now >= nextFastScan)
        {
            nextFastScan = now.AddMilliseconds(100);
            FastShootingScan();
        }

        if (now >= nextOfficerScan)
        {
            nextOfficerScan = now.AddSeconds(3);

            ScanOfficers(player);
            MaintainIncidents();
        }

        if (now >= nextBehaviourScan)
        {
            nextBehaviourScan = now.AddSeconds(1);
            UpdatePoliceBehaviour(player);
        }

        if (now >= nextTrafficScan)
        {
            nextTrafficScan = now.AddSeconds(2);
            UpdateTrafficEnforcement(player);
        }

        if (now >= nextReport)
        {
            nextReport = now.AddSeconds(15);

            WriteLog(
                "SYSTEM STATISTICS" +
                " | OFFICERS: " + officers.Count +
                " | INCIDENTS: " + incidents.Count +
                " | TRAFFIC STOPS: " + trafficStops.Count +
                " | SHOOTING EVENTS: " + shootingEvents +
                " | BEHAVIOUR COMMANDS: " + behaviourCommands +
                " | TRAFFIC STOPS CREATED: " + trafficStopsCreated +
                " | TRAFFIC STOPS COMPLETED: " + trafficStopsCompleted +
                " | PURSUITS: " + pursuitsDetected +
                " | TRAFFIC ERRORS: " + trafficErrors);

            shootingChecks = 0;
            shootingEvents = 0;
            behaviourCommands = 0;
            trafficStopsCreated = 0;
            trafficStopsCompleted = 0;
            pursuitsDetected = 0;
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

    // ==========================================
    // PHASE 1: POLICE INTELLIGENCE
    // ==========================================

    private void ScanOfficers(Ped player)
    {
        try
        {
            Ped[] nearby =
                World.GetNearbyPeds(player, OFFICER_DISTANCE);

            HashSet<int> detected = new HashSet<int>();

            foreach (Ped officer in nearby)
            {
                if (officer == null || !officer.Exists())
                    continue;

                if (officer.PedType != PedType.Cop)
                    continue;

                int handle = officer.Handle;

                detected.Add(handle);

                OfficerRecord record;

                if (!officers.TryGetValue(handle, out record))
                {
                    record = new OfficerRecord();

                    record.Handle = handle;
                    record.Entity = officer;
                    record.TargetClass = "NO IDENTIFIED TARGET";
                    record.LastSeen = DateTime.UtcNow;
                    record.LastCommand = DateTime.MinValue;
                    record.LastThreatSeen = DateTime.MinValue;

                    officers[handle] = record;

                    WriteLog(
                        "NEW POLICE OFFICER TRACKED | ID: " +
                        handle);
                }

                record.Entity = officer;
                record.LastSeen = DateTime.UtcNow;

                record.Armed = Function.Call<bool>(
                    Hash.IS_PED_ARMED,
                    handle,
                    7);

                record.InCombat = Function.Call<bool>(
                    Hash.IS_PED_IN_COMBAT,
                    handle,
                    0);

                UpdateCombatTarget(record, player);
                UpdateOfficerIncident(record);

                WriteLogIfChanged(record);
            }

            List<int> lost = new List<int>();

            foreach (KeyValuePair<int, OfficerRecord> entry
                in officers)
            {
                if (!detected.Contains(entry.Key) &&
                    (DateTime.UtcNow -
                     entry.Value.LastSeen).TotalSeconds > 12)
                {
                    lost.Add(entry.Key);
                }
            }

            foreach (int id in lost)
            {
                WriteLog(
                    "OFFICER TRACKING ENDED | ID: " + id);

                officers.Remove(id);
            }

            WriteLog(
                "POLICE INTELLIGENCE SUMMARY" +
                " | TRACKED OFFICERS: " + officers.Count +
                " | ACTIVE INCIDENTS: " + incidents.Count);
        }
        catch (Exception ex)
        {
            WriteLog(
                "OFFICER SCAN ERROR: " + ex.Message);
        }
    }

    private void WriteLogIfChanged(OfficerRecord record)
    {
        string state =
            record.Shooting ? "SHOOTING" :
            record.InCombat ? "COMBAT" :
            record.Armed ? "ARMED" :
            "NORMAL";

        if (record.TargetClass == null)
            record.TargetClass = "NO IDENTIFIED TARGET";

        WriteLog(
            "OFFICER STATUS" +
            " | ID: " + record.Handle +
            " | STATE: " + state +
            " | TARGET: " + record.TargetClass +
            " | INCIDENT: " + record.IncidentId);
    }

    private void UpdateCombatTarget(
        OfficerRecord record,
        Ped player)
    {
        if (!record.InCombat && !record.Shooting)
        {
            record.TargetHandle = 0;
            record.TargetClass = "NO IDENTIFIED TARGET";
            return;
        }

        try
        {
            int target = Function.Call<int>(
                (Hash)COMBAT_TARGET_NATIVE,
                record.Handle,
                false);

            if (target == 0)
                return;

            if (!Function.Call<bool>(
                Hash.DOES_ENTITY_EXIST,
                target))
                return;

            record.TargetHandle = target;

            if (target == player.Handle)
            {
                record.TargetClass = "PLAYER";
            }
            else if (Function.Call<bool>(
                Hash.IS_ENTITY_A_PED,
                target))
            {
                PedType type = Function.Call<PedType>(
                    Hash.GET_PED_TYPE,
                    target);

                record.TargetClass =
                    type == PedType.Cop
                    ? "POLICE OFFICER"
                    : "NON-POLICE PED";
            }
            else if (Function.Call<bool>(
                Hash.IS_ENTITY_A_VEHICLE,
                target))
            {
                record.TargetClass = "VEHICLE";
            }
            else
            {
                record.TargetClass = "OTHER ENTITY";
            }
        }
        catch (Exception ex)
        {
            WriteLog(
                "COMBAT TARGET ERROR: " + ex.Message);
        }
    }

    // ==========================================
    // PHASE 1: SHARED INCIDENTS
    // ==========================================

    private void UpdateOfficerIncident(
        OfficerRecord record)
    {
        if (!record.InCombat && !record.Shooting)
        {
            ReleaseOfficerIfInactive(record);
            return;
        }

        record.LastThreatSeen = DateTime.UtcNow;

        SharedIncident incident = null;

        if (record.TargetHandle != 0)
        {
            foreach (SharedIncident existing
                in incidents.Values)
            {
                if (existing.TargetHandle ==
                    record.TargetHandle)
                {
                    incident = existing;
                    break;
                }
            }
        }

        if (incident == null &&
            record.IncidentId != 0)
        {
            incidents.TryGetValue(
                record.IncidentId,
                out incident);
        }

        if (incident == null)
        {
            incident = new SharedIncident();

            incident.Id = nextIncidentId++;
            incident.TargetHandle = record.TargetHandle;
            incident.TargetClass = record.TargetClass;
            incident.PrimaryOfficer = record.Handle;
            incident.ThreatLevel = "NORMAL";
            incident.StartTime = DateTime.UtcNow;
            incident.LastThreatSeen = DateTime.UtcNow;

            incidents[incident.Id] = incident;

            WriteLog(
                "SHARED INCIDENT CREATED" +
                " | ID: " + incident.Id +
                " | PRIMARY OFFICER: " + record.Handle);
        }

        incident.Officers.Add(record.Handle);

        incident.LastThreatSeen = DateTime.UtcNow;

        if (record.TargetHandle != 0)
        {
            incident.TargetHandle = record.TargetHandle;
            incident.TargetClass = record.TargetClass;
        }

        record.IncidentId = incident.Id;

        incident.ThreatLevel =
            record.Shooting ? "CRITICAL" :
            record.TargetClass == "PLAYER" ? "HIGH" :
            "CAUTION";

        WriteLog(
            "INCIDENT UPDATED" +
            " | INCIDENT: " + incident.Id +
            " | OFFICER: " + record.Handle +
            " | THREAT: " + incident.ThreatLevel);
    }

    private void ReleaseOfficerIfInactive(
        OfficerRecord record)
    {
        if (record.IncidentId == 0)
            return;

        if ((DateTime.UtcNow -
            record.LastThreatSeen).TotalSeconds <
            INCIDENT_RELEASE)
            return;

        SharedIncident incident;

        if (incidents.TryGetValue(
            record.IncidentId,
            out incident))
        {
            incident.Officers.Remove(record.Handle);

            WriteLog(
                "OFFICER RELEASED FROM INCIDENT" +
                " | INCIDENT: " + incident.Id +
                " | OFFICER: " + record.Handle);

            if (incident.Officers.Count == 0)
            {
                incidents.Remove(incident.Id);

                WriteLog(
                    "INCIDENT RESOLVED | ID: " +
                    incident.Id);
            }
        }

        record.IncidentId = 0;
    }

    private void MaintainIncidents()
    {
        List<int> remove = new List<int>();

        foreach (SharedIncident incident in incidents.Values)
        {
            if (incident.Officers.Count == 0 &&
                (DateTime.UtcNow -
                 incident.LastThreatSeen).TotalSeconds > 8)
            {
                remove.Add(incident.Id);
            }
        }

        foreach (int id in remove)
        {
            incidents.Remove(id);

            WriteLog(
                "SHARED INCIDENT CLOSED | ID: " + id);
        }
    }

    // ==========================================
    // PHASE 2: ACTIVE POLICE AI
    // ==========================================

    private void FastShootingScan()
    {
        Ped player = Game.Player.Character;

        if (player == null || !player.Exists())
            return;

        foreach (OfficerRecord record in officers.Values)
        {
            try
            {
                if (record.Entity == null ||
                    !record.Entity.Exists())
                    continue;

                if (record.Entity.Handle != record.Handle)
                    continue;

                shootingChecks++;

                bool shooting = Function.Call<bool>(
                    Hash.IS_PED_SHOOTING,
                    record.Handle);

                if (shooting && !record.Shooting)
                {
                    shootingEvents++;

                    record.LastThreatSeen = DateTime.UtcNow;

                    SharedIncident incident;

                    if (record.IncidentId != 0 &&
                        incidents.TryGetValue(
                            record.IncidentId,
                            out incident))
                    {
                        incident.ShootingEvents++;
                        incident.LastThreatSeen = DateTime.UtcNow;
                        incident.ThreatLevel = "CRITICAL";
                    }

                    WriteLog(
                        "RAPID GUNFIRE DETECTED" +
                        " | OFFICER: " + record.Handle);
                }

                record.Shooting = shooting;

                if (shooting)
                {
                    UpdateCombatTarget(record, player);
                }
            }
            catch (Exception ex)
            {
                WriteLog(
                    "RAPID SHOOTING SCAN ERROR: " +
                    ex.Message);
            }
        }
    }

    private void UpdatePoliceBehaviour(Ped player)
    {
        foreach (SharedIncident incident in incidents.Values)
        {
            if (incident.TargetClass != "PLAYER")
                continue;

            if (incident.TargetHandle != player.Handle)
                continue;

            foreach (int handle in incident.Officers)
            {
                OfficerRecord record;

                if (!officers.TryGetValue(handle, out record))
                    continue;

                if (handle == incident.PrimaryOfficer)
                    continue;

                if (record.Entity == null ||
                    !record.Entity.Exists())
                    continue;

                if (record.Entity.IsDead ||
                    player.IsDead)
                    continue;

                if (!record.InCombat && !record.Shooting)
                    continue;

                if (record.TargetHandle != player.Handle)
                    continue;

                if (record.Entity.Position.DistanceTo(
                    player.Position) > SUPPORT_DISTANCE)
                    continue;

                if ((DateTime.UtcNow -
                    record.LastCommand).TotalSeconds <
                    COMMAND_COOLDOWN)
                    continue;

                try
                {
                    Function.Call(
                        Hash.TASK_COMBAT_PED,
                        handle,
                        player.Handle,
                        0,
                        16);

                    Function.Call(
                        Hash.SET_PED_KEEP_TASK,
                        handle,
                        true);

                    record.LastCommand = DateTime.UtcNow;

                    behaviourCommands++;

                    WriteLog(
                        "SUPPORT ENGAGEMENT ISSUED" +
                        " | INCIDENT: " + incident.Id +
                        " | OFFICER: " + handle);
                }
                catch (Exception ex)
                {
                    WriteLog(
                        "SUPPORT COMMAND ERROR: " +
                        ex.Message);
                }
            }
        }
    }

    // ==========================================
    // PHASE 3: TRAFFIC ENFORCEMENT
    // ==========================================

    private void UpdateTrafficEnforcement(Ped player)
    {
        try
        {
            DetectPlayerTrafficStop(player);
            DetectNpcTrafficStops(player);
            MaintainTrafficStops(player);
        }
        catch (Exception ex)
        {
            trafficErrors++;

            WriteLog(
                "TRAFFIC ENFORCEMENT ERROR: " +
                ex.Message);
        }
    }

    // ==========================================
    // PLAYER TRAFFIC STOP MONITOR
    // ==========================================

    private void DetectPlayerTrafficStop(Ped player)
    {
        if (!player.IsInVehicle())
            return;

        Vehicle vehicle = player.CurrentVehicle;

        if (vehicle == null || !vehicle.Exists())
            return;

        int vehicleHandle = vehicle.Handle;

        if (FindTrafficStopByVehicle(vehicleHandle) != null)
            return;

        foreach (OfficerRecord officer in officers.Values)
        {
            if (officer.Entity == null ||
                !officer.Entity.Exists())
                continue;

            if (officer.Entity.IsDead)
                continue;

            float distance =
                officer.Entity.Position.DistanceTo(
                    vehicle.Position);

            if (distance > 35f)
                continue;

            if (!officer.Entity.IsInVehicle())
                continue;

            Vehicle policeVehicle =
                officer.Entity.CurrentVehicle;

            if (policeVehicle == null ||
                !policeVehicle.Exists())
                continue;

            if (!IsPoliceVehicle(policeVehicle))
                continue;

            CreateTrafficStop(
                vehicleHandle,
                player.Handle,
                officer.Handle,
                "PLAYER");

            break;
        }
    }

    // ==========================================
    // NPC TRAFFIC STOP MONITOR
    // ==========================================

    private void DetectNpcTrafficStops(Ped player)
    {
        Vehicle[] vehicles =
            World.GetNearbyVehicles(player, TRAFFIC_DISTANCE);

        foreach (Vehicle vehicle in vehicles)
        {
            if (vehicle == null || !vehicle.Exists())
                continue;

            if (vehicle.IsDead)
                continue;

            if (vehicle.Speed < 12f)
                continue;

            if (vehicle.Driver == null ||
                !vehicle.Driver.Exists())
                continue;

            Ped driver = vehicle.Driver;

            if (driver.Handle == player.Handle)
                continue;

            if (driver.PedType == PedType.Cop)
                continue;

            if (FindTrafficStopByVehicle(
                vehicle.Handle) != null)
                continue;

            OfficerRecord nearbyOfficer =
                FindNearbyPoliceOfficer(vehicle.Position, 35f);

            if (nearbyOfficer == null)
                continue;

            if (!IsSuspiciousDriving(vehicle, driver))
                continue;

            CreateTrafficStop(
                vehicle.Handle,
                driver.Handle,
                nearbyOfficer.Handle,
                "NPC");
        }
    }

    private bool IsSuspiciousDriving(
        Vehicle vehicle,
        Ped driver)
    {
        try
        {
            float speed = vehicle.Speed;

            if (speed > 38f)
                return true;

            if (driver.IsInCombat)
                return true;

            return false;
        }
        catch
        {
            return false;
        }
    }

    // ==========================================
    // POLICE VEHICLE IDENTIFICATION
    // ==========================================

    private uint CalculateModelHash(string modelName)
    {
        uint hash = 0;

        string name = modelName.ToLowerInvariant();

        unchecked
        {
            foreach (char character in name)
            {
                hash += (byte)character;
                hash += hash << 10;
                hash ^= hash >> 6;
            }

            hash += hash << 3;
            hash ^= hash >> 11;
            hash += hash << 15;
        }

        return hash;
    }

    private bool IsPoliceVehicle(Vehicle vehicle)
    {
        try
        {
            if (vehicle == null || !vehicle.Exists())
                return false;

            uint modelHash =
                unchecked((uint)vehicle.Model.Hash);

            foreach (string modelName in PoliceVehicleModels)
            {
                uint policeHash =
                    CalculateModelHash(modelName);

                if (modelHash == policeHash)
                    return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            WriteLog(
                "POLICE VEHICLE IDENTIFICATION ERROR: " +
                ex.Message);

            return false;
        }
    }

    // ==========================================
    // NEARBY OFFICER SEARCH
    // ==========================================

    private OfficerRecord FindNearbyPoliceOfficer(
        Vector3 position,
        float distance)
    {
        OfficerRecord closest = null;
        float closestDistance = distance;

        foreach (OfficerRecord record in officers.Values)
        {
            if (record.Entity == null ||
                !record.Entity.Exists())
                continue;

            float current =
                record.Entity.Position.DistanceTo(position);

            if (current < closestDistance)
            {
                closestDistance = current;
                closest = record;
            }
        }

        return closest;
    }

    // ==========================================
    // TRAFFIC STOP CREATION
    // ==========================================

    private void CreateTrafficStop(
        int vehicleHandle,
        int driverHandle,
        int officerHandle,
        string stopType)
    {
        TrafficStop stop = new TrafficStop();

        stop.Id = nextTrafficStopId++;
        stop.VehicleHandle = vehicleHandle;
        stop.DriverHandle = driverHandle;
        stop.OfficerHandle = officerHandle;

        stop.StopType = stopType;
        stop.State = "INTERCEPTION DETECTED";

        stop.StartTime = DateTime.UtcNow;
        stop.LastUpdate = DateTime.UtcNow;
        stop.StateTime = DateTime.UtcNow;

        trafficStops[stop.Id] = stop;

        trafficStopsCreated++;

        WriteLog(
            "TRAFFIC STOP CREATED" +
            " | STOP: " + stop.Id +
            " | TYPE: " + stopType +
            " | VEHICLE: " + vehicleHandle +
            " | DRIVER: " + driverHandle +
            " | OFFICER: " + officerHandle);
    }

    private TrafficStop FindTrafficStopByVehicle(
        int vehicleHandle)
    {
        foreach (TrafficStop stop in trafficStops.Values)
        {
            if (stop.VehicleHandle == vehicleHandle)
                return stop;
        }

        return null;
    }

    // ==========================================
    // TRAFFIC STOP STATE MACHINE
    // ==========================================

    private void MaintainTrafficStops(Ped player)
    {
        List<int> completed = new List<int>();

        foreach (TrafficStop stop in trafficStops.Values)
        {
            try
            {
                Vehicle vehicle =
                    FindVehicle(stop.VehicleHandle);

                Ped driver =
                    FindPed(stop.DriverHandle);

                OfficerRecord officer;

                if (vehicle == null ||
                    driver == null ||
                    !officers.TryGetValue(
                        stop.OfficerHandle,
                        out officer))
                {
                    completed.Add(stop.Id);
                    continue;
                }

                if (officer.Entity == null ||
                    !officer.Entity.Exists())
                {
                    completed.Add(stop.Id);
                    continue;
                }

                if (driver.IsDead || vehicle.IsDead)
                {
                    stop.State = "STOP TERMINATED";
                    completed.Add(stop.Id);
                    continue;
                }

                double elapsed =
                    (DateTime.UtcNow -
                     stop.StateTime).TotalSeconds;

                switch (stop.State)
                {
                    case "INTERCEPTION DETECTED":

                        if (stop.StopType == "PLAYER")
                        {
                            stop.State = "PLAYER WARNING";
                        }
                        else
                        {
                            stop.State = "NPC INTERCEPTION";
                        }

                        ChangeTrafficState(stop);
                        break;

                    case "PLAYER WARNING":

                        NotifyPlayerTrafficStop(player);

                        stop.State = "PLAYER AWAITING STOP";
                        ChangeTrafficState(stop);
                        break;

                    case "PLAYER AWAITING STOP":

                        if (!player.IsInVehicle())
                        {
                            stop.State = "PLAYER EXITED VEHICLE";
                            ChangeTrafficState(stop);
                        }
                        else if (elapsed > 35)
                        {
                            CompleteTrafficStop(stop);
                            completed.Add(stop.Id);
                        }

                        break;

                    case "PLAYER EXITED VEHICLE":

                        stop.State = "PLAYER DOCUMENT CHECK";
                        ChangeTrafficState(stop);
                        break;

                    case "PLAYER DOCUMENT CHECK":

                        if (!stop.LicenceChecked)
                        {
                            stop.LicenceChecked = true;

                            WriteLog(
                                "SIMULATED PLAYER LICENCE CHECK" +
                                " | STOP: " + stop.Id);
                        }

                        if (!stop.RegistrationChecked)
                        {
                            stop.RegistrationChecked = true;

                            WriteLog(
                                "SIMULATED PLAYER REGISTRATION CHECK" +
                                " | STOP: " + stop.Id);
                        }

                        stop.State = "PLAYER STOP COMPLETE";
                        ChangeTrafficState(stop);
                        break;

                    case "PLAYER STOP COMPLETE":

                        CompleteTrafficStop(stop);
                        completed.Add(stop.Id);
                        break;

                    case "NPC INTERCEPTION":

                        if (elapsed > 2)
                        {
                            stop.State = "NPC VEHICLE STOP REQUESTED";
                            ChangeTrafficState(stop);
                        }

                        break;

                    case "NPC VEHICLE STOP REQUESTED":

                        RequestNpcVehicleStop(vehicle, driver);

                        if (vehicle.Speed < 2f)
                        {
                            stop.State = "NPC VEHICLE STOPPED";
                            ChangeTrafficState(stop);
                        }
                        else if (elapsed > 20)
                        {
                            stop.State = "PURSUIT";
                            stop.DriverFled = true;
                            ChangeTrafficState(stop);
                        }

                        break;

                    case "NPC VEHICLE STOPPED":

                        if (elapsed > 2)
                        {
                            stop.State = "NPC DOCUMENT CHECK";
                            ChangeTrafficState(stop);
                        }

                        break;

                    case "NPC DOCUMENT CHECK":

                        if (!stop.LicenceChecked)
                        {
                            stop.LicenceChecked = true;

                            WriteLog(
                                "SIMULATED NPC LICENCE CHECK" +
                                " | STOP: " + stop.Id);
                        }

                        if (!stop.RegistrationChecked)
                        {
                            stop.RegistrationChecked = true;

                            WriteLog(
                                "SIMULATED NPC REGISTRATION CHECK" +
                                " | STOP: " + stop.Id);
                        }

                        stop.State = "NPC STOP COMPLETE";
                        ChangeTrafficState(stop);
                        break;

                    case "NPC STOP COMPLETE":

                        CompleteTrafficStop(stop);
                        completed.Add(stop.Id);
                        break;

                    case "PURSUIT":

                        UpdatePursuit(stop, vehicle, driver);
                        break;
                }

                stop.LastUpdate = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                trafficErrors++;

                WriteLog(
                    "TRAFFIC STOP ERROR" +
                    " | STOP: " + stop.Id +
                    " | ERROR: " + ex.Message);
            }
        }

        foreach (int id in completed)
            trafficStops.Remove(id);
    }

    private void ChangeTrafficState(TrafficStop stop)
    {
        stop.StateTime = DateTime.UtcNow;

        WriteLog(
            "TRAFFIC STOP STATE CHANGE" +
            " | STOP: " + stop.Id +
            " | STATE: " + stop.State);
    }

    // ==========================================
    // PLAYER INTERACTION
    // ==========================================

    private void NotifyPlayerTrafficStop(Ped player)
    {
        GTA.UI.Notification.PostTicker(
            "~b~POLICE~s~: Please pull over and stop your vehicle.",
            true);

        WriteLog(
            "PLAYER TRAFFIC STOP REQUESTED");
    }

    // ==========================================
    // NPC VEHICLE STOP
    // ==========================================

    private void RequestNpcVehicleStop(
        Vehicle vehicle,
        Ped driver)
    {
        if (!vehicle.Exists() || !driver.Exists())
            return;

        Function.Call(
            Hash.TASK_VEHICLE_TEMP_ACTION,
            driver.Handle,
            vehicle.Handle,
            27,
            5000);

        Function.Call(
            Hash.SET_PED_KEEP_TASK,
            driver.Handle,
            true);
    }

    // ==========================================
    // PURSUIT SYSTEM
    // ==========================================

    private void UpdatePursuit(
        TrafficStop stop,
        Vehicle vehicle,
        Ped driver)
    {
        if (!stop.DriverFled)
        {
            stop.DriverFled = true;
            pursuitsDetected++;

            WriteLog(
                "FLEEING DRIVER DETECTED" +
                " | STOP: " + stop.Id +
                " | DRIVER: " + driver.Handle);
        }

        OfficerRecord officer;

        if (!officers.TryGetValue(
            stop.OfficerHandle,
            out officer))
            return;

        if (officer.Entity == null ||
            !officer.Entity.Exists())
            return;

        if (!officer.Entity.IsInVehicle())
            return;

        Vehicle policeVehicle =
            officer.Entity.CurrentVehicle;

        if (policeVehicle == null ||
            !policeVehicle.Exists())
            return;

        Function.Call(
            Hash.TASK_VEHICLE_CHASE,
            officer.Handle,
            driver.Handle);

        Function.Call(
            Hash.SET_PED_KEEP_TASK,
            officer.Handle,
            true);

        WriteLog(
            "PURSUIT RESPONSE UPDATED" +
            " | STOP: " + stop.Id +
            " | PURSUIT OFFICER: " +
            officer.Handle);
    }

    // ==========================================
    // VEHICLE AND PED LOOKUPS
    // ==========================================

    private Vehicle FindVehicle(int handle)
    {
        try
        {
            if (!Function.Call<bool>(
                Hash.DOES_ENTITY_EXIST,
                handle))
                return null;

            Vehicle[] vehicles = World.GetAllVehicles();

            foreach (Vehicle vehicle in vehicles)
            {
                if (vehicle != null &&
                    vehicle.Exists() &&
                    vehicle.Handle == handle)
                    return vehicle;
            }
        }
        catch { }

        return null;
    }

    private Ped FindPed(int handle)
    {
        try
        {
            if (!Function.Call<bool>(
                Hash.DOES_ENTITY_EXIST,
                handle))
                return null;

            Ped[] peds = World.GetAllPeds();

            foreach (Ped ped in peds)
            {
                if (ped != null &&
                    ped.Exists() &&
                    ped.Handle == handle)
                    return ped;
            }
        }
        catch { }

        return null;
    }

    // ==========================================
    // TRAFFIC STOP COMPLETION
    // ==========================================

    private void CompleteTrafficStop(TrafficStop stop)
    {
        trafficStopsCompleted++;

        WriteLog(
            "TRAFFIC STOP COMPLETED" +
            " | STOP: " + stop.Id +
            " | TYPE: " + stop.StopType +
            " | LICENCE CHECKED: " +
            stop.LicenceChecked +
            " | REGISTRATION CHECKED: " +
            stop.RegistrationChecked);

        if (!stop.CitationIssued)
        {
            stop.CitationIssued = true;

            WriteLog(
                "TRAFFIC ENFORCEMENT RESULT RECORDED" +
                " | STOP: " + stop.Id +
                " | RESULT: SIMULATED WARNING");
        }
    }
}
