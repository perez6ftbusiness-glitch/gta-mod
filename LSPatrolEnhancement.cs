using System;
using System.IO;
using System.Collections.Generic;
using System.Windows.Forms;
using GTA;
using GTA.Native;
using GTA.Math;
using GTA.UI;

public class LSPatrolEnhancement : Script
{
    private class OfficerRecord
    {
        public int Handle;
        public Ped Entity;
        public bool Armed;
        public bool InCombat;
        public bool Shooting;
        public int TargetHandle;
        public string TargetClass = "NO IDENTIFIED TARGET";
        public int IncidentId;
        public DateTime LastSeen;
        public DateTime LastThreatSeen;
    }

    private class SharedIncident
    {
        public int Id;
        public int TargetHandle;
        public string TargetClass;
        public int PrimaryOfficer;
        public HashSet<int> Officers = new HashSet<int>();
        public string ThreatLevel;
        public DateTime StartTime;
        public DateTime LastThreatSeen;
        public int ShootingEvents;
    }

    private readonly Dictionary<int, OfficerRecord> officers =
        new Dictionary<int, OfficerRecord>();

    private readonly Dictionary<int, SharedIncident> incidents =
        new Dictionary<int, SharedIncident>();

    private string logPath;
    private DateTime nextOfficerScan = DateTime.MinValue;
    private DateTime nextFastScan = DateTime.MinValue;
    private DateTime nextReport = DateTime.MinValue;
    private int nextIncidentId = 1;
    private int shootingChecks;
    private int shootingEvents;

    // Independent menu state. F10 and B are deliberately not used.
    private readonly Keys menuKey = Keys.F9;
    private bool menuOpen;
    private bool previousMenuKey;
    private bool previousUp;
    private bool previousDown;
    private bool previousEnter;
    private bool previousBack;
    private int menuSelection;
    private DateTime nextMenuRefresh = DateTime.MinValue;

    private readonly string[] menuItems =
    {
        "Request Backup",
        "Partner Management",
        "Tactical Support",
        "Request EMS",
        "Prisoner Transport",
        "Traffic Control",
        "Active Incident Management",
        "Release Responding Units",
        "Close Menu"
    };

    private const ulong COMBAT_TARGET_NATIVE = 0x32C27A11307B01CCUL;
    private const float OFFICER_DISTANCE = 60f;
    private const double INCIDENT_RELEASE = 8.0;

    public LSPatrolEnhancement()
    {
        try
        {
            string baseDir = Path.GetDirectoryName(
                typeof(LSPatrolEnhancement).Assembly.Location);

            string folder = Path.Combine(baseDir, "LSPatrolEnhancement");
            Directory.CreateDirectory(folder);
            logPath = Path.Combine(folder, "intelligence.log");

            WriteLog("LSPATROL ENHANCEMENT INITIALIZED");
            WriteLog("PHASE 1 POLICE INTELLIGENCE ONLINE");
            WriteLog("SHARED INCIDENT COORDINATION ONLINE");
            WriteLog("INDEPENDENT MENU ONLINE | KEY: F9");
            WriteLog("LSPATROL CONTROLS RESERVED | F10 / B");
            WriteLog("PLAYER-ATTACK SUPPORT COMMAND DISABLED");
            WriteLog("AUTOMATIC TRAFFIC-STOP PROTOTYPE DISABLED");
        }
        catch { }

        Tick += OnTick;
    }

    private void OnTick(object sender, EventArgs e)
    {
        Ped player = Game.Player.Character;
        if (player == null || !player.Exists())
            return;

        HandleMenuInput();

        DateTime now = DateTime.UtcNow;

        if (now >= nextFastScan)
        {
            nextFastScan = now.AddMilliseconds(100);
            FastShootingScan(player);
        }

        if (now >= nextOfficerScan)
        {
            nextOfficerScan = now.AddSeconds(3);
            ScanOfficers(player);
            MaintainIncidents();
        }

        if (now >= nextReport)
        {
            nextReport = now.AddSeconds(15);
            WriteLog(
                "SYSTEM STATISTICS | OFFICERS: " + officers.Count +
                " | INCIDENTS: " + incidents.Count +
                " | SHOOTING CHECKS: " + shootingChecks +
                " | SHOOTING EVENTS: " + shootingEvents);
            shootingChecks = 0;
            shootingEvents = 0;
        }

        if (menuOpen && now >= nextMenuRefresh)
        {
            nextMenuRefresh = now.AddMilliseconds(150);
            DrawMenu();
        }
    }

    private void HandleMenuInput()
    {
        bool f9 = Game.IsKeyPressed(menuKey);
        bool up = Game.IsKeyPressed(Keys.Up);
        bool down = Game.IsKeyPressed(Keys.Down);
        bool enter = Game.IsKeyPressed(Keys.Enter);
        bool back = Game.IsKeyPressed(Keys.Back);

        if (f9 && !previousMenuKey)
        {
            menuOpen = !menuOpen;
            nextMenuRefresh = DateTime.MinValue;
            WriteLog(menuOpen ? "ENHANCEMENT MENU OPENED" : "ENHANCEMENT MENU CLOSED");
            if (menuOpen)
                GTA.UI.Notification.PostTicker("~b~LSPATROL ENHANCEMENT~s~: Menu opened (F9)", true);
        }

        if (menuOpen)
        {
            if (up && !previousUp)
                menuSelection = (menuSelection - 1 + menuItems.Length) % menuItems.Length;

            if (down && !previousDown)
                menuSelection = (menuSelection + 1) % menuItems.Length;

            if (enter && !previousEnter)
                SelectMenuItem();

            if (back && !previousBack)
            {
                menuOpen = false;
                WriteLog("ENHANCEMENT MENU CLOSED");
            }
        }

        previousMenuKey = f9;
        previousUp = up;
        previousDown = down;
        previousEnter = enter;
        previousBack = back;
    }

    private void DrawMenu()
    {
        string display = "~b~LSPATROL ENHANCEMENT~s~\n";
        display += "~c~Independent menu | F9 to close~s~\n\n";

        for (int i = 0; i < menuItems.Length; i++)
        {
            display += (i == menuSelection ? "~y~> " : "~w~  ");
            display += menuItems[i] + "~s~\n";
        }

        display += "\n~c~UP/DOWN: Navigate   ENTER: Select   BACKSPACE: Close~s~";
        Screen.ShowSubtitle(display, 1);
    }

    private void SelectMenuItem()
    {
        string selected = menuItems[menuSelection];

        if (selected == "Close Menu")
        {
            menuOpen = false;
            WriteLog("ENHANCEMENT MENU CLOSED");
            return;
        }

        // These are menu command placeholders in this foundation build.
        // No units are spawned or commandeered until the command systems
        // are implemented and tested independently.
        WriteLog("MENU COMMAND SELECTED | " + selected + " | STATUS: NOT CONNECTED YET");

        GTA.UI.Notification.PostTicker(
            "~b~ENHANCEMENT~s~: " + selected + " selected. Service system not connected yet.",
            true);
    }

    private void WriteLog(string message)
    {
        try
        {
            if (string.IsNullOrEmpty(logPath))
                return;

            File.AppendAllText(
                logPath,
                DateTime.Now.ToString("HH:mm:ss") + " | " +
                message + Environment.NewLine);
        }
        catch { }
    }

    private void ScanOfficers(Ped player)
    {
        try
        {
            Ped[] nearby = World.GetNearbyPeds(player, OFFICER_DISTANCE);
            HashSet<int> detected = new HashSet<int>();

            foreach (Ped officer in nearby)
            {
                if (officer == null || !officer.Exists() ||
                    officer.PedType != PedType.Cop)
                    continue;

                int handle = officer.Handle;
                detected.Add(handle);

                OfficerRecord record;
                if (!officers.TryGetValue(handle, out record))
                {
                    record = new OfficerRecord();
                    record.Handle = handle;
                    record.Entity = officer;
                    record.LastSeen = DateTime.UtcNow;
                    record.LastThreatSeen = DateTime.MinValue;
                    officers[handle] = record;
                    WriteLog("NEW POLICE OFFICER TRACKED | ID: " + handle);
                }

                record.Entity = officer;
                record.LastSeen = DateTime.UtcNow;
                record.Armed = Function.Call<bool>(Hash.IS_PED_ARMED, handle, 7);
                record.InCombat = Function.Call<bool>(Hash.IS_PED_IN_COMBAT, handle, 0);

                UpdateCombatTarget(record, player);
                UpdateOfficerIncident(record);
            }

            List<int> lost = new List<int>();
            foreach (KeyValuePair<int, OfficerRecord> entry in officers)
            {
                if (!detected.Contains(entry.Key) &&
                    (DateTime.UtcNow - entry.Value.LastSeen).TotalSeconds > 12)
                    lost.Add(entry.Key);
            }

            foreach (int id in lost)
            {
                WriteLog("OFFICER TRACKING ENDED | ID: " + id);
                officers.Remove(id);
            }

            WriteLog(
                "POLICE INTELLIGENCE SUMMARY | TRACKED OFFICERS: " +
                officers.Count + " | ACTIVE INCIDENTS: " + incidents.Count);
        }
        catch (Exception ex)
        {
            WriteLog("OFFICER SCAN ERROR: " + ex.Message);
        }
    }

    private void UpdateCombatTarget(OfficerRecord record, Ped player)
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
                (Hash)COMBAT_TARGET_NATIVE, record.Handle, false);

            if (target == 0 ||
                !Function.Call<bool>(Hash.DOES_ENTITY_EXIST, target))
                return;

            record.TargetHandle = target;

            if (target == player.Handle)
                record.TargetClass = "PLAYER";
            else if (Function.Call<bool>(Hash.IS_ENTITY_A_PED, target))
            {
                PedType type = Function.Call<PedType>(Hash.GET_PED_TYPE, target);
                record.TargetClass = type == PedType.Cop
                    ? "POLICE OFFICER" : "NON-POLICE PED";
            }
            else if (Function.Call<bool>(Hash.IS_ENTITY_A_VEHICLE, target))
                record.TargetClass = "VEHICLE";
            else
                record.TargetClass = "OTHER ENTITY";
        }
        catch (Exception ex)
        {
            WriteLog("COMBAT TARGET ERROR: " + ex.Message);
        }
    }

    private void UpdateOfficerIncident(OfficerRecord record)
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
            foreach (SharedIncident existing in incidents.Values)
            {
                if (existing.TargetHandle == record.TargetHandle)
                {
                    incident = existing;
                    break;
                }
            }
        }

        if (incident == null && record.IncidentId != 0)
            incidents.TryGetValue(record.IncidentId, out incident);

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

            WriteLog("SHARED INCIDENT CREATED | ID: " + incident.Id +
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
        incident.ThreatLevel = record.Shooting ? "CRITICAL" :
            record.TargetClass == "PLAYER" ? "HIGH" : "CAUTION";

        WriteLog("INCIDENT UPDATED | INCIDENT: " + incident.Id +
            " | OFFICER: " + record.Handle +
            " | TARGET: " + record.TargetClass +
            " | THREAT: " + incident.ThreatLevel);
    }

    private void ReleaseOfficerIfInactive(OfficerRecord record)
    {
        if (record.IncidentId == 0 ||
            (DateTime.UtcNow - record.LastThreatSeen).TotalSeconds < INCIDENT_RELEASE)
            return;

        SharedIncident incident;
        if (incidents.TryGetValue(record.IncidentId, out incident))
        {
            incident.Officers.Remove(record.Handle);
            WriteLog("OFFICER RELEASED FROM INCIDENT | INCIDENT: " +
                incident.Id + " | OFFICER: " + record.Handle);

            if (incident.Officers.Count == 0)
            {
                incidents.Remove(incident.Id);
                WriteLog("INCIDENT RESOLVED | ID: " + incident.Id);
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
                (DateTime.UtcNow - incident.LastThreatSeen).TotalSeconds > INCIDENT_RELEASE)
                remove.Add(incident.Id);
        }

        foreach (int id in remove)
        {
            incidents.Remove(id);
            WriteLog("SHARED INCIDENT CLOSED | ID: " + id);
        }
    }

    private void FastShootingScan(Ped player)
    {
        foreach (OfficerRecord record in officers.Values)
        {
            try
            {
                if (record.Entity == null || !record.Entity.Exists() ||
                    record.Entity.Handle != record.Handle)
                    continue;

                shootingChecks++;
                bool shooting = Function.Call<bool>(
                    Hash.IS_PED_SHOOTING, record.Handle);

                if (shooting && !record.Shooting)
                {
                    shootingEvents++;
                    record.LastThreatSeen = DateTime.UtcNow;

                    SharedIncident incident;
                    if (record.IncidentId != 0 &&
                        incidents.TryGetValue(record.IncidentId, out incident))
                    {
                        incident.ShootingEvents++;
                        incident.LastThreatSeen = DateTime.UtcNow;
                        incident.ThreatLevel = "CRITICAL";
                    }

                    WriteLog("RAPID GUNFIRE DETECTED | OFFICER: " + record.Handle);
                }

                record.Shooting = shooting;
                if (shooting)
                    UpdateCombatTarget(record, player);
            }
            catch (Exception ex)
            {
                WriteLog("RAPID SHOOTING SCAN ERROR: " + ex.Message);
            }
        }
    }
}
