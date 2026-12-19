using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;

using GTA;
using GTA.Native;
using GTA.Math;

public class LSPatrolEnhancement : Script
{
    // =====================================================
    // LSPATROL ENHANCEMENT
    // =====================================================

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private const int KEY_F9 = 0x78;
    private const int KEY_UP = 0x26;
    private const int KEY_DOWN = 0x28;
    private const int KEY_ENTER = 0x0D;
    private const int KEY_BACKSPACE = 0x08;

    private bool IsKeyDown(int key)
    {
        return (GetAsyncKeyState(key) & 0x8000) != 0;
    }

    private class OfficerRecord
    {
        public int Handle;
        public Ped Entity;
        public bool Armed;
        public bool InCombat;
        public bool Shooting;
        public int TargetHandle;
        public string TargetClass;
        public DateTime LastSeen;
        public DateTime LastShot;
    }

    private class SharedIncident
    {
        public int Id;
        public int TargetHandle;
        public string TargetClass;

        public HashSet<int> Officers =
            new HashSet<int>();

        public int ShootingEvents;
        public DateTime Created;
        public DateTime LastActivity;
    }

    private readonly Dictionary<int, OfficerRecord> officers =
        new Dictionary<int, OfficerRecord>();

    private readonly Dictionary<int, SharedIncident> incidents =
        new Dictionary<int, SharedIncident>();

    private readonly string logFolder =
        "scripts/LSPatrolEnhancement";

    private readonly string logFile =
        "scripts/LSPatrolEnhancement/intelligence.log";

    // =====================================================
    // MENU
    // =====================================================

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

    private bool menuOpen;
    private int menuSelection;

    private bool f9WasPressed;
    private bool upWasPressed;
    private bool downWasPressed;
    private bool enterWasPressed;
    private bool backWasPressed;

    // =====================================================
    // TIMERS
    // =====================================================

    private DateTime lastOfficerScan = DateTime.MinValue;
    private DateTime lastFastScan = DateTime.MinValue;
    private DateTime lastReport = DateTime.MinValue;

    private int nextIncidentId = 1;

    private const float OFFICER_SCAN_DISTANCE = 60f;

    private const int FAST_SCAN_INTERVAL = 150;
    private const int OFFICER_SCAN_INTERVAL = 2500;
    private const int REPORT_INTERVAL = 15000;

    // =====================================================
    // INITIALIZATION
    // =====================================================

    public LSPatrolEnhancement()
    {
        Interval = 100;

        Tick += OnTick;
        Aborted += OnAborted;

        try
        {
            Directory.CreateDirectory(logFolder);
        }
        catch
        {
        }

        Log("========================================");
        Log("LSPATROL ENHANCEMENT INITIALIZED");
        Log("PHASE 1 POLICE INTELLIGENCE ONLINE");
        Log("SHARED INCIDENT COORDINATION ONLINE");
        Log("RAPID GUNFIRE MONITOR ONLINE");
        Log("INDEPENDENT F9 MENU ONLINE");
        Log("LSPATROL DUTY SYSTEM PRESERVED");
        Log("========================================");

        GTA.UI.Screen.ShowSubtitle(
            "LSPatrol Enhancement ~g~ONLINE~w~ | F9",
            5000
        );
    }

    // =====================================================
    // MAIN UPDATE
    // =====================================================

    private void OnTick(object sender, EventArgs e)
    {
        HandleMenuInput();

        if (menuOpen)
            DrawMenu();

        DateTime now = DateTime.Now;

        if ((now - lastFastScan).TotalMilliseconds >= FAST_SCAN_INTERVAL)
        {
            lastFastScan = now;
            FastShootingScan();
        }

        if ((now - lastOfficerScan).TotalMilliseconds >= OFFICER_SCAN_INTERVAL)
        {
            lastOfficerScan = now;

            ScanOfficers();
            MaintainIncidents();
        }

        if ((now - lastReport).TotalMilliseconds >= REPORT_INTERVAL)
        {
            lastReport = now;
            WriteStatusReport();
        }
    }

    // =====================================================
    // INDEPENDENT F9 MENU INPUT
    // =====================================================

    private void HandleMenuInput()
    {
        bool f9 = IsKeyDown(KEY_F9);

        if (f9 && !f9WasPressed)
        {
            menuOpen = !menuOpen;
            menuSelection = 0;

            Log(menuOpen ? "ENHANCEMENT MENU OPENED" :
                "ENHANCEMENT MENU CLOSED");
        }

        f9WasPressed = f9;

        if (!menuOpen)
            return;

        bool up = IsKeyDown(KEY_UP);

        if (up && !upWasPressed)
        {
            menuSelection--;

            if (menuSelection < 0)
                menuSelection = menuItems.Length - 1;
        }

        upWasPressed = up;

        bool down = IsKeyDown(KEY_DOWN);

        if (down && !downWasPressed)
        {
            menuSelection++;

            if (menuSelection >= menuItems.Length)
                menuSelection = 0;
        }

        downWasPressed = down;

        bool enter = IsKeyDown(KEY_ENTER);

        if (enter && !enterWasPressed)
            ExecuteMenuSelection();

        enterWasPressed = enter;

        bool back = IsKeyDown(KEY_BACKSPACE);

        if (back && !backWasPressed)
            menuOpen = false;

        backWasPressed = back;
    }

    // =====================================================
    // MENU DISPLAY
    // =====================================================

    private void DrawMenu()
    {
        string display = "~b~LSPATROL ENHANCEMENT~w~\n";
        display += "--------------------------\n";

        for (int i = 0; i < menuItems.Length; i++)
        {
            if (i == menuSelection)
                display += "~y~> " + menuItems[i] + "~w~\n";
            else
                display += "  " + menuItems[i] + "\n";
        }

        display += "--------------------------\n";
        display += "~c~UP/DOWN: Navigate | ENTER: Select";
        display += "\nBACKSPACE: Close";

        GTA.UI.Screen.ShowSubtitle(display, 1);
    }

    // =====================================================
    // MENU ACTIONS
    // =====================================================

    private void ExecuteMenuSelection()
    {
        switch (menuSelection)
        {
            case 0:
                RequestBackup();
                break;

            case 1:
                PartnerManagement();
                break;

            case 2:
                TacticalSupport();
                break;

            case 3:
                RequestEMS();
                break;

            case 4:
                RequestPrisonerTransport();
                break;

            case 5:
                TrafficControl();
                break;

            case 6:
                ShowIncidentManagement();
                break;

            case 7:
                ReleaseRespondingUnits();
                break;

            case 8:
                menuOpen = false;
                break;
        }
    }

    private void RequestBackup()
    {
        Log("BACKUP REQUEST SELECTED");
        Notify("Backup dispatch integration pending.");
    }

    private void PartnerManagement()
    {
        Log("PARTNER MANAGEMENT SELECTED");
        Notify("Partner management integration pending.");
    }

    private void TacticalSupport()
    {
        Log("TACTICAL SUPPORT SELECTED");
        Notify("Tactical support integration pending.");
    }

    private void RequestEMS()
    {
        Log("EMS REQUEST SELECTED");
        Notify("EMS integration pending.");
    }

    private void RequestPrisonerTransport()
    {
        Log("PRISONER TRANSPORT SELECTED");
        Notify("Prisoner transport integration pending.");
    }

    private void TrafficControl()
    {
        Log("TRAFFIC CONTROL SELECTED");
        Notify("Traffic control integration pending.");
    }

    private void ShowIncidentManagement()
    {
        Notify(
            "Incidents: " + incidents.Count +
            " | Officers: " + officers.Count
        );
    }

    private void ReleaseRespondingUnits()
    {
        Log("RELEASE RESPONDING UNITS SELECTED");
        Notify("Release integration pending.");
    }

    // =====================================================
    // PHASE 1: OFFICER INTELLIGENCE
    // =====================================================

    private void ScanOfficers()
    {
        Ped player = Game.Player.Character;

        if (player == null || !player.Exists())
            return;

        Ped[] nearby = World.GetNearbyPeds(
            player,
            OFFICER_SCAN_DISTANCE
        );

        HashSet<int> detected = new HashSet<int>();

        foreach (Ped ped in nearby)
        {
            if (ped == null || !ped.Exists())
                continue;

            if (ped.Handle == player.Handle)
                continue;

            if (ped.PedType != PedType.Cop)
                continue;

            int handle = ped.Handle;

            detected.Add(handle);

            OfficerRecord record;

            if (!officers.TryGetValue(handle, out record))
            {
                record = new OfficerRecord();

                record.Handle = handle;
                record.Entity = ped;
                record.LastSeen = DateTime.Now;

                officers[handle] = record;

                Log("OFFICER DETECTED: " + handle);
            }

            record.Entity = ped;
            record.LastSeen = DateTime.Now;

            UpdateOfficerIntelligence(record);
        }

        List<int> remove = new List<int>();

        foreach (KeyValuePair<int, OfficerRecord> pair in officers)
        {
            if (!detected.Contains(pair.Key) &&
                (DateTime.Now - pair.Value.LastSeen).TotalSeconds > 20)
            {
                remove.Add(pair.Key);
            }
        }

        foreach (int handle in remove)
            officers.Remove(handle);
    }

    // =====================================================
    // OFFICER INTELLIGENCE
    // =====================================================

    private void UpdateOfficerIntelligence(OfficerRecord record)
    {
        Ped ped = record.Entity;

        if (ped == null || !ped.Exists())
            return;

        record.Armed = Function.Call<bool>(
            Hash.IS_PED_ARMED,
            ped.Handle,
            7
        );

        record.InCombat = Function.Call<bool>(
            Hash.IS_PED_IN_COMBAT,
            ped.Handle,
            0
        );

        record.Shooting = Function.Call<bool>(
            Hash.IS_PED_SHOOTING,
            ped.Handle
        );

        int target = Function.Call<int>(
            (Hash)0x32C27A11307B01CC,
            ped.Handle
        );

        record.TargetHandle = target;
        record.TargetClass = ClassifyTarget(target);

        if (record.InCombat && target != 0)
            RegisterIncident(record, target);
    }

    // =====================================================
    // TARGET CLASSIFICATION
    // =====================================================

    private string ClassifyTarget(int handle)
    {
        if (handle == 0)
            return "UNKNOWN";

        if (!Function.Call<bool>(
            Hash.DOES_ENTITY_EXIST,
            handle))
            return "UNKNOWN";

        if (Function.Call<bool>(
            Hash.IS_ENTITY_A_PED,
            handle))
        {
            int type = Function.Call<int>(
                Hash.GET_PED_TYPE,
                handle
            );

            if (type == 4)
                return "POLICE OFFICER";

            return "PED";
        }

        if (Function.Call<bool>(
            Hash.IS_ENTITY_A_VEHICLE,
            handle))
            return "VEHICLE";

        return "OTHER ENTITY";
    }

    // =====================================================
    // SHARED INCIDENT COORDINATION
    // =====================================================

    private void RegisterIncident(
        OfficerRecord officer,
        int targetHandle)
    {
        SharedIncident incident = null;

        foreach (SharedIncident existing in incidents.Values)
        {
            if (existing.TargetHandle == targetHandle)
            {
                incident = existing;
                break;
            }
        }

        if (incident == null)
        {
            incident = new SharedIncident();

            incident.Id = nextIncidentId++;
            incident.TargetHandle = targetHandle;
            incident.TargetClass = officer.TargetClass;
            incident.Created = DateTime.Now;
            incident.LastActivity = DateTime.Now;

            incidents[incident.Id] = incident;

            Log(
                "NEW INCIDENT #" + incident.Id +
                " TARGET: " + incident.TargetClass
            );
        }

        incident.Officers.Add(officer.Handle);
        incident.LastActivity = DateTime.Now;
    }

    private void MaintainIncidents()
    {
        List<int> expired = new List<int>();

        foreach (KeyValuePair<int, SharedIncident> pair in incidents)
        {
            if ((DateTime.Now - pair.Value.LastActivity).TotalSeconds > 30)
                expired.Add(pair.Key);
        }

        foreach (int id in expired)
        {
            incidents.Remove(id);
            Log("INCIDENT #" + id + " CLOSED");
        }
    }

    // =====================================================
    // RAPID GUNFIRE MONITOR
    // =====================================================

    private void FastShootingScan()
    {
        foreach (OfficerRecord record in officers.Values)
        {
            Ped ped = record.Entity;

            if (ped == null || !ped.Exists())
                continue;

            bool shooting = Function.Call<bool>(
                Hash.IS_PED_SHOOTING,
                ped.Handle
            );

            if (shooting && !record.Shooting)
            {
                record.LastShot = DateTime.Now;

                SharedIncident incident =
                    FindIncidentByOfficer(record.Handle);

                if (incident != null)
                {
                    incident.ShootingEvents++;
                    incident.LastActivity = DateTime.Now;
                }

                Log("OFFICER GUNFIRE DETECTED: " + record.Handle);
            }

            record.Shooting = shooting;
        }
    }

    private SharedIncident FindIncidentByOfficer(int handle)
    {
        foreach (SharedIncident incident in incidents.Values)
        {
            if (incident.Officers.Contains(handle))
                return incident;
        }

        return null;
    }

    // =====================================================
    // STATUS REPORT
    // =====================================================

    private void WriteStatusReport()
    {
        int armed = 0;
        int combat = 0;
        int shooting = 0;

        foreach (OfficerRecord record in officers.Values)
        {
            if (record.Armed)
                armed++;

            if (record.InCombat)
                combat++;

            if (record.Shooting)
                shooting++;
        }

        Log(
            "STATUS | OFFICERS: " + officers.Count +
            " | ARMED: " + armed +
            " | COMBAT: " + combat +
            " | SHOOTING: " + shooting +
            " | INCIDENTS: " + incidents.Count
        );
    }

    // =====================================================
    // NOTIFICATIONS
    // =====================================================

    private void Notify(string message)
    {
        GTA.UI.Screen.ShowSubtitle(
            "~b~LSPATROL ENHANCEMENT~w~\n" + message,
            3500
        );

        Log(message);
    }

    // =====================================================
    // LOGGING
    // =====================================================

    private void Log(string message)
    {
        try
        {
            string line =
                DateTime.Now.ToString("HH:mm:ss") +
                " | " + message;

            File.AppendAllText(
                logFile,
                line + Environment.NewLine
            );
        }
        catch
        {
        }
    }

    // =====================================================
    // CLEANUP
    // =====================================================

    private void OnAborted(object sender, EventArgs e)
    {
        Log("LSPATROL ENHANCEMENT SHUTDOWN");

        officers.Clear();
        incidents.Clear();
    }
}
