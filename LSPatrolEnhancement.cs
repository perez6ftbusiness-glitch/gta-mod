using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using LemonUI;
using LemonUI.Menus;

public class LSPatrolEnhancement : Script
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private ObjectPool pool = new ObjectPool();
    private NativeMenu mainMenu = new NativeMenu("LSPD CAD & STATION", "BACKUP, LOCKER, ARMORY & FLEET");
    private NativeMenu backupMenu = new NativeMenu("DISPATCH BACKUP", "UNITS, TRANSPORT, TOW, AIR & EMS");
    private NativeMenu lockerMenu = new NativeMenu("LOCKER ROOM", "TACTICAL ATO, AGENCY UNIFORMS & PARTNER");
    private NativeMenu armoryMenu = new NativeMenu("MRPD ARMORY", "TACTICAL WEAPONS & GEAR");
    private NativeMenu garageMenu = new NativeMenu("FLEET GARAGE", "VEHICLES & LIVERIES");

    private Hashtable aiState = new Hashtable();
    private HashSet<int> ownedEntities = new HashSet<int>();
    private List<Vehicle> backupVehicles = new List<Vehicle>();
    private List<Ped> backupPeds = new List<Ped>();
    private List<Ped> stationStaff = new List<Ped>();

    private int nextScan = 0, uniformPreset = 0, vestStyle = 1, beltStyle = 0, hatStyle = 0, facePreset = 0, hairPreset = 2;
    private bool announced = false, stationReady = false, interiorLoaded = false, f7WasDown = false;
    private Ped partnerPed = null;
    private Vehicle deptCar = null;

    private readonly Vector3 mrpdCenter = new Vector3(445.0f, -985.0f, 30.7f);
    private readonly Vector3 lockerSpot = new Vector3(450.1f, -992.5f, 30.7f);
    private readonly Vector3 armorySpot = new Vector3(452.3f, -980.1f, 30.7f);
    private readonly Vector3 garageSpot = new Vector3(453.5f, -1017.8f, 28.4f);
    private readonly Vector3 jailSpot = new Vector3(461.5f, -994.3f, 24.9f);

    private readonly int[] copDoors = {
        631614199, -1320876379, 185711165, -2023754432,
        -1033001619, 1557126584, -1437850419, 749848321,
        -1156020871, 1145337974, -844496820, 464151082,
        320433149, -1524959147, 9467943
    };

    public LSPatrolEnhancement()
    {
        SetupMenus();
        Tick += OnTick;
    }
    private void SetupMenus()
    {
        pool.Add(mainMenu);
        pool.Add(backupMenu);
        pool.Add(lockerMenu);
        pool.Add(armoryMenu);
        pool.Add(garageMenu);

        mainMenu.AddSubMenu(backupMenu);
        mainMenu.AddSubMenu(lockerMenu);
        mainMenu.AddSubMenu(armoryMenu);
        mainMenu.AddSubMenu(garageMenu);

        AddBackupBtn("Request Tactical LSPD Patrol Backup (Code 3)", "2 Tactical LSPD Officers respond & hold scene.", "police3", "s_m_y_atocop", "PATROL");
        AddBackupBtn("Request Tactical Sheriff Backup (Code 3)", "2 Tactical Sheriff Deputies respond in Granger SUV.", "sheriff2", "s_m_y_atosher", "PATROL");
        AddBackupBtn("Request SWAT Tactical Team (NOOSE)", "4 Heavily armored SWAT operators with Rifles.", "riot", "s_m_y_swat_01", "PATROL");
        AddBackupBtn("Request Prisoner Transport Van", "Transport van arrives & loads nearest cuffed suspect.", "policet", "s_m_y_atocop", "TRANSPORT");
        AddBackupBtn("Request Police Tow Truck", "Tow truck arrives to hook up & clear stopped vehicle.", "towtruck", "s_m_y_construct_01", "TOW");
        AddBackupBtn("Request LSPD Air Support (Helicopter)", "Police Maverick circles overhead until Code 4.", "polmav", "s_m_m_pilot_02", "AIR");
        AddBackupBtn("Request EMS Ambulance (Paramedics)", "Paramedics arrive & revive downed peds.", "ambulance", "s_m_m_paramedic_01", "EMS");
        AddBackupBtn("Request Coroner Van (Fatal Scene)", "Coroners arrive & clear fatal bodies.", "speedo", "s_m_m_scientist_01", "CORONER");

        var itemCode4 = new NativeItem("~g~Call Code 4 (Dismiss All Backup & Vehicles)~s~", "Orders all backup, transport, tow, air & EMS units to drive away.");
        itemCode4.Activated += (s, e) => DismissAllBackup();
        backupMenu.Add(itemCode4);

        AddLockerBtn("~b~Equip Tactical LSPD Officer (Add-On ATO)~s~", () => EquipPedUniform("s_m_y_atocop", "Tactical LSPD Officer"));
        AddLockerBtn("~y~Equip Tactical Sheriff Deputy (Add-On ATO)~s~", () => EquipPedUniform("s_m_y_atosher", "Tactical Sheriff Deputy"));
        AddLockerBtn("Equip Standard LSPD Patrol Officer", () => EquipPedUniform("s_m_y_cop_01", "LSPD Patrol Officer"));
        AddLockerBtn("Equip Standard Sheriff Deputy", () => EquipPedUniform("s_m_y_sheriff_01", "Sheriff Deputy"));
        AddLockerBtn("Equip SAHP Highway Trooper", () => EquipPedUniform("s_m_y_hwaycop_01", "SAHP Highway Trooper"));
        AddLockerBtn("Equip NOOSE SWAT Operator", () => EquipPedUniform("s_m_y_swat_01", "NOOSE SWAT Operator"));
        AddLockerBtn("Custom MP Male: LSPD / Sheriff Uniform", () => EquipEupOutfit(false, uniformPreset));
        AddLockerBtn("Custom MP Female: LSPD / Sheriff Uniform", () => EquipEupOutfit(true, uniformPreset));
        AddLockerBtn("Cycle Tactical Vest / Armor", () => { vestStyle = (vestStyle + 1) % 5; ApplyUniform(Game.Player.Character); });
        AddLockerBtn("Cycle Hat / Helmet", () => { hatStyle = (hatStyle + 1) % 5; ApplyUniform(Game.Player.Character); });
        AddLockerBtn("~b~Spawn Tactical LSPD Partner (ATO)~s~", () => SpawnPartner("s_m_y_atocop", false, false));
        AddLockerBtn("~y~Spawn Tactical Sheriff Partner (ATO)~s~", () => SpawnPartner("s_m_y_atosher", false, false));
        AddLockerBtn("Spawn Standard LSPD Partner", () => SpawnPartner("s_m_y_cop_01", false, false));
        AddLockerBtn("Spawn K9 Police Dog Partner", () => SpawnPartner("a_c_rottweiler", true, false));
        AddLockerBtn("Dismiss Partner", () => { if (partnerPed != null && partnerPed.Exists()) partnerPed.Delete(); partnerPed = null; });
        AddArmoryBtn("Equip Full Duty Belt + Rifle + 100% Armor", 0, 0);
        AddArmoryBtn("Combat Pistol (9mm Duty Sidearm)", 0x5EF9FEC4, 180);
        AddArmoryBtn("Stun Gun (X26 Taser)", 0x3656C8C1, 100);
        AddArmoryBtn("Carbine Rifle (M4 Patrol Rifle)", 0x83BF0278, 300);
        AddArmoryBtn("Pump Shotgun", 0x1D073A89, 80);
        AddArmoryBtn("Nightstick & Duty Flashlight", 0x678B81B1, 1);
        AddFleetBtn("LSPD Stanier Cruiser", "police");
        AddFleetBtn("LSPD Buffalo Interceptor", "police2");
        AddFleetBtn("LSPD Torrence Interceptor", "police3");
        AddFleetBtn("Unmarked Detective Cruiser", "police4");
        AddFleetBtn("SAHP Police Motorcycle", "policeb");
        AddFleetBtn("Sheriff Cruiser", "sheriff");
        AddFleetBtn("Sheriff Granger SUV", "sheriff2");
        AddFleetBtn("SWAT Riot BearCat", "riot");
        AddFleetBtn("Prisoner Transport Van", "policet");

        var itemLiv = new NativeItem("Cycle Vehicle Livery (Department Skin)", "Switches livery/decals on your current patrol vehicle.");
        itemLiv.Activated += (s, e) =>
        {
            Vehicle v = Game.Player.Character.IsInVehicle() ? Game.Player.Character.CurrentVehicle : deptCar;
            if (v != null && v.Exists())
            {
                int count = Function.Call<int>(Hash.GET_VEHICLE_LIVERY_COUNT, v.Handle);
                if (count > 0)
                {
                    int cur = Function.Call<int>(Hash.GET_VEHICLE_LIVERY, v.Handle);
                    int next = (cur + 1) % count;
                    Function.Call(Hash.SET_VEHICLE_LIVERY, v.Handle, next);
                    Notification.PostTicker("~b~[Fleet Garage]~s~ Livery #" + (next + 1) + " applied.", true);
                }
            }
        };
        garageMenu.Add(itemLiv);
    }

    private void AddBackupBtn(string title, string desc, string vModel, string pModel, string role)
    {
        var item = new NativeItem(title, desc);
        item.Activated += (s, e) => SpawnBackupUnit(title, vModel, pModel, role);
        backupMenu.Add(item);
    }

    private void AddLockerBtn(string title, Action act)
    {
        var item = new NativeItem(title, "Customize officer & partner gear.");
        item.Activated += (s, e) => act();
        lockerMenu.Add(item);
    }
    private void AddArmoryBtn(string title, uint wep, int ammo)
    {
        var item = new NativeItem(title, "Sign out from MRPD Armory.");
        item.Activated += (s, e) =>
        {
            Ped me = Game.Player.Character;
            me.Armor = 100;
            if (wep == 0)
            {
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x678B81B1, 1, false, false);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x8BB05FD7, 1, false, false);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x3656C8C1, 100, false, false);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x5EF9FEC4, 180, false, false);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x83BF0278, 300, false, false);
            }
            else
            {
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, wep, ammo, false, true);
                if (wep == 0x678B81B1) Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x8BB05FD7, 1, false, false);
            }
            Notification.PostTicker("~y~[Armory]~s~ " + title + " equipped.", true);
        };
        armoryMenu.Add(item);
    }

    private void AddFleetBtn(string title, string vModel)
    {
        var item = new NativeItem(title, "Deploy vehicle in MRPD Garage or curbside.");
        item.Activated += (s, e) =>
        {
            if (deptCar != null && deptCar.Exists()) deptCar.Delete();
            Ped me = Game.Player.Character;
            Vector3 pos = (me.Position.DistanceTo(mrpdCenter) < 60f) ? garageSpot : me.GetOffsetPosition(new Vector3(0f, 5.5f, 0f));
            deptCar = World.CreateVehicle(new Model(vModel), pos, me.Heading);
            if (deptCar != null && deptCar.Exists())
            {
                deptCar.PlaceOnGround();
                deptCar.IsPersistent = true;
                ownedEntities.Add(deptCar.Handle);
                me.SetIntoVehicle(deptCar, VehicleSeat.Driver);
                if (partnerPed != null && partnerPed.Exists())
                    partnerPed.SetIntoVehicle(deptCar, VehicleSeat.Passenger);
                Notification.PostTicker("~g~[Fleet Garage]~s~ " + title + " deployed.", true);
            }
        };
        garageMenu.Add(item);
    }

    private void EquipPedUniform(string modelName, string label)
    {
        Model m = new Model(modelName);
        if (!m.IsValid)
        {
            string fallback = modelName.Contains("sher") ? "s_m_y_sheriff_01" : "s_m_y_cop_01";
            m = new Model(fallback);
        }
        Game.Player.ChangeModel(m);
        Ped me = Game.Player.Character;
        me.Armor = 100;
        Function.Call(Hash.SET_PED_AS_COP, me.Handle, true);
        Function.Call(Hash.SET_PED_DEFAULT_COMPONENT_VARIATION, me.Handle);
        Notification.PostTicker("~b~[Locker Room]~s~ Equipped: " + label + "!", true);
    }

    private void EquipEupOutfit(bool female, int preset)
    {
        uniformPreset = (preset + 1) % 4;
        string targetModel = female ? "mp_f_freemode_01" : "mp_m_freemode_01";
        if (Game.Player.Character.Model.Hash != Game.GenerateHash(targetModel))
            Game.Player.ChangeModel(new Model(targetModel));
        Ped me = Game.Player.Character;
        me.Armor = 100;
        Function.Call(Hash.SET_PED_AS_COP, me.Handle, true);
        ApplyUniform(me);
        Notification.PostTicker("~b~[Locker Room]~s~ Custom MP Uniform #" + (uniformPreset + 1) + " equipped!", true);
    }
    private void ApplyUniform(Ped p)
    {
        if (p == null || !p.Exists()) return;
        int h = p.Handle;
        int mh = p.Model.Hash;
        if (mh != unchecked((int)0x705E61F2) && mh != unchecked((int)0x9C9EFFD8))
        {
            Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 9, vestStyle % 2, 0, 0);
            if (hatStyle % 2 == 0) Function.Call(Hash.CLEAR_PED_PROP, h, 0);
            else Function.Call(Hash.SET_PED_PROP_INDEX, h, 0, 0, 0, true);
            return;
        }
        bool isFemale = (mh == unchecked((int)0x9C9EFFD8));
        int[] tops = { 55, 220, 222, 50 };
        int[] topTex = { 0, 0, 0, 0 };
        int[] arms = { 0, 11, 11, 17 };
        int[] pants = { 35, 35, 33, 87 };
        int[] pantTex = { 0, 1, 0, 0 };
        int[] vests = { 0, 11, 12, 16, 15 };
        int[] belts = { 58, 122, 129, 130, 15 };
        int[] hats = { -1, 46, 13, 18, 117 };
        int idx = uniformPreset % 4;

        Function.Call(Hash.SET_PED_HEAD_BLEND_DATA, h, facePreset, facePreset, 0, facePreset, facePreset, 0, 0.5f, 0.5f, 0f, false);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 2, hairPreset, 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 3, isFemale ? 14 : arms[idx], 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 4, pants[idx], pantTex[idx], 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 6, 25, 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 8, belts[beltStyle % 5], 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 9, vests[vestStyle % 5], 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 11, tops[idx], topTex[idx], 0);
        int hatId = hats[hatStyle % 5];
        if (hatId < 0) Function.Call(Hash.CLEAR_PED_PROP, h, 0);
        else Function.Call(Hash.SET_PED_PROP_INDEX, h, 0, hatId, 0, true);
    }

    private void SpawnPartner(string modelName, bool isK9, bool isEupMp)
    {
        if (partnerPed != null && partnerPed.Exists()) partnerPed.Delete();
        Ped me = Game.Player.Character;
        Model pm = new Model(modelName);
        if (!pm.IsValid)
        {
            string fallback = modelName.Contains("sher") ? "s_m_y_sheriff_01" : "s_m_y_cop_01";
            pm = new Model(fallback);
        }
        partnerPed = World.CreatePed(pm, me.GetOffsetPosition(new Vector3(1.8f, 0.5f, 0f)), me.Heading);
        if (partnerPed != null && partnerPed.Exists())
        {
            partnerPed.IsPersistent = true;
            partnerPed.BlockPermanentEvents = true;
            ownedEntities.Add(partnerPed.Handle);
            partnerPed.Armor = 100;
            Function.Call(Hash.SET_PED_AS_COP, partnerPed.Handle, true);
            if (!isK9)
            {
                if (isEupMp) ApplyUniform(partnerPed);
                else
                {
                    Function.Call(Hash.SET_PED_DEFAULT_COMPONENT_VARIATION, partnerPed.Handle);
                    if (modelName == "s_m_y_cop_01" || modelName == "s_m_y_sheriff_01")
                        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, partnerPed.Handle, 9, 1, 0, 0);
                }
                Function.Call(Hash.GIVE_WEAPON_TO_PED, partnerPed.Handle, 0x5EF9FEC4, 180, false, true);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, partnerPed.Handle, 0x83BF0278, 240, false, false);
            }
            if (me.IsInVehicle()) partnerPed.SetIntoVehicle(me.CurrentVehicle, VehicleSeat.Passenger);
            Notification.PostTicker(isK9 ? "~b~[K9 Unit]~s~ Police K9 partner deployed!" : "~b~[Partner]~s~ Uniformed partner reporting for duty!", true);
        }
    }
    private void SpawnBackupUnit(string label, string vModel, string pModel, string role)
    {
        try
        {
            Ped me = Game.Player.Character;
            Vector3 spawnPos = (role == "AIR") ? me.GetOffsetPosition(new Vector3(0f, -90f, 55f)) : me.GetOffsetPosition(new Vector3(0f, -55f, 0f));
            if (role != "AIR")
            {
                OutputArgument outPos = new OutputArgument();
                OutputArgument outHead = new OutputArgument();
                if (Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING, spawnPos.X, spawnPos.Y, spawnPos.Z, outPos, outHead, 1, 3.0f, 0))
                    spawnPos = outPos.GetResult<Vector3>();
            }

            Model vm = new Model(vModel);
            Model pm = new Model(pModel);
            if (!pm.IsValid)
            {
                string fallback = pModel.Contains("sher") ? "s_m_y_sheriff_01" : "s_m_y_cop_01";
                pm = new Model(fallback);
            }
            if (!vm.IsValid || !pm.IsValid) { Notification.PostTicker("~r~[Dispatch]~s~ Model unavailable.", true); return; }

            Vehicle bv = World.CreateVehicle(vm, spawnPos, me.Heading);
            if (bv == null || !bv.Exists()) return;
            if (role != "AIR") bv.PlaceOnGround();
            bv.IsPersistent = true;
            bv.IsSirenActive = (role == "PATROL" || role == "EMS");
            ownedEntities.Add(bv.Handle);
            backupVehicles.Add(bv);

            int seats = (vModel == "riot") ? 3 : 1;
            for (int i = -1; i <= seats; i++)
            {
                Ped bp = bv.CreatePedOnSeat((VehicleSeat)i, pm);
                if (bp != null && bp.Exists())
                {
                    bp.IsPersistent = true;
                    bp.Armor = 100;
                    Function.Call(Hash.SET_PED_DEFAULT_COMPONENT_VARIATION, bp.Handle);
                    ownedEntities.Add(bp.Handle);
                    backupPeds.Add(bp);
                    if (role == "PATROL" || role == "TRANSPORT" || role == "AIR")
                    {
                        Function.Call(Hash.SET_PED_AS_COP, bp.Handle, true);
                        uint wep = (vModel == "riot") ? 0x83BF0278u : 0x5EF9FEC4u;
                        Function.Call(Hash.GIVE_WEAPON_TO_PED, bp.Handle, wep, 240, false, true);
                    }
                    if (i == -1)
                    {
                        if (role == "AIR")
                            Function.Call(Hash.TASK_HELI_MISSION, bp.Handle, bv.Handle, 0, me.Handle, 0f, 0f, 0f, 9, 25f, 35f, -1f, 60, 20, -1f, 0);
                        else
                        {
                            Vector3 parkTarget = me.GetOffsetPosition(new Vector3(2.2f, -10f, 0f));
                            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD, bp.Handle, bv.Handle, parkTarget.X, parkTarget.Y, parkTarget.Z, 18f, 0, bv.Model.Hash, 786468, 4.0f, true);
                        }
                    }
                }
            }
            Notification.PostTicker("~b~[Dispatch]~s~ " + label + " en route (holds until Code 4).", true);
        }
        catch { Notification.PostTicker("~r~[Dispatch]~s~ Unit unavailable right now.", true); }
    }

    private void DismissAllBackup()
    {
        foreach (Ped p in backupPeds)
        {
            if (p != null && p.Exists())
            {
                p.BlockPermanentEvents = false;
                p.IsPersistent = false;
                p.Task.ClearAll();
                Vehicle v = p.LastVehicle;
                if (v != null && v.Exists())
                {
                    if (v.Driver == null || !v.Driver.Exists())
                    {
                        p.SetIntoVehicle(v, VehicleSeat.Driver);
                        if (v.Model.Hash == unchecked((int)0x1517D4D9))
                            Function.Call(Hash.TASK_HELI_MISSION, p.Handle, v.Handle, 0, 0, 1500f, 1500f, 180f, 4, 35f, 20f, -1f, 120, 40, -1f, 0);
                        else
                            Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, p.Handle, v.Handle, 20f, 786603);
                    }
                    else if (v.IsSeatFree(VehicleSeat.Passenger))
                        p.SetIntoVehicle(v, VehicleSeat.Passenger);
                    else
                        p.Delete();
                }
                else p.Delete();
            }
        }
        foreach (Vehicle v in backupVehicles)
        {
            if (v != null && v.Exists())
            {
                v.IsSirenActive = false;
                v.IsPersistent = false;
                ownedEntities.Remove(v.Handle);
            }
        }
        backupPeds.Clear();
        backupVehicles.Clear();
        Notification.PostTicker("~g~[Dispatch Code 4]~s~ All backup units are departing the scene!", true);
    }

    private bool IsSwat(Ped p)
    {
        int m = p.Model.Hash;
        return m == unchecked((int)0x8D8F1B10) || m == unchecked((int)0xB3F3FE34) || m == unchecked((int)0x5E3DA4A4);
    }

    private bool IsGun(uint w)
    {
        return w != 0xA2719263 && w != 0x3656C8C1 && w != 0x678B81B1 && w != 0x958A4A8F && w != 0x4E875F73 && w != 0xF9DCBF2D;
    }
    private void UpdateStationAndMarkers(Ped me)
    {
        if (me.Position.DistanceTo(mrpdCenter) > 65f) { interiorLoaded = false; return; }

        if (!interiorLoaded)
        {
            interiorLoaded = true;
            Function.Call(Hash.REQUEST_IPL, "v_int_40");
            int interior = Function.Call<int>(Hash.GET_INTERIOR_AT_COORDS, mrpdCenter.X, mrpdCenter.Y, mrpdCenter.Z);
            if (interior != 0) Function.Call(Hash.SET_INTERIOR_ACTIVE, interior, true);
            foreach (int dh in copDoors)
                Function.Call(Hash.SET_STATE_OF_CLOSEST_DOOR_OF_TYPE, dh, me.Position.X, me.Position.Y, me.Position.Z, false, 0f, false);
        }

        if (!stationReady || stationStaff.Count == 0 || !stationStaff[0].Exists())
        {
            stationReady = true;
            stationStaff.Clear();
            AddStaff("s_m_y_atocop", new Vector3(441.2f, -978.9f, 30.7f), 180f, "WORLD_HUMAN_CLIPBOARD", false);
            AddStaff("s_m_y_atocop", new Vector3(448.6f, -973.2f, 30.7f), 180f, "WORLD_HUMAN_CLIPBOARD", false);
            AddStaff("s_f_y_cop_01", new Vector3(453.2f, -980.1f, 30.7f), 90f, "WORLD_HUMAN_GUARD_STAND", false);
            AddStaff("s_m_y_atosher", new Vector3(447.2f, -988.5f, 30.7f), 270f, "WORLD_HUMAN_COP_IDLES", false);
            AddStaff("s_m_y_atocop", new Vector3(461.5f, -989.2f, 24.9f), 90f, "WORLD_HUMAN_GUARD_STAND", false);
            AddStaff("s_m_y_prisoner_01", new Vector3(460.2f, -994.3f, 24.9f), 270f, "WORLD_HUMAN_STAND_IMPATIENT", true);
        }
    }

    private void DrawStationMarkers(Ped me)
    {
        if (me.Position.DistanceTo(mrpdCenter) > 65f) return;

        World.DrawMarker(MarkerType.VerticalCylinder, lockerSpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.1f, 1.1f, 0.8f), Color.FromArgb(160, 180, 90, 255));
        World.DrawMarker(MarkerType.VerticalCylinder, armorySpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.1f, 1.1f, 0.8f), Color.FromArgb(160, 255, 165, 0));
        World.DrawMarker(MarkerType.VerticalCylinder, garageSpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.8f, 1.8f, 0.8f), Color.FromArgb(160, 50, 205, 50));
        World.DrawMarker(MarkerType.VerticalCylinder, jailSpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.3f, 1.3f, 0.8f), Color.FromArgb(160, 220, 50, 50));

        if (me.Position.DistanceTo(lockerSpot) < 1.6f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to open ~p~Locker Room & Partner Menu~s~.");
            if (Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) lockerMenu.Visible = true;
        }
        else if (me.Position.DistanceTo(armorySpot) < 1.6f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to open ~y~MRPD Armory~s~.");
            if (Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) armoryMenu.Visible = true;
        }
        else if (me.Position.DistanceTo(garageSpot) < 2.2f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to open ~g~Fleet Garage & Liveries~s~.");
            if (Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) garageMenu.Visible = true;
        }
        else if (me.Position.DistanceTo(jailSpot) < 2.0f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("~r~[MRPD Booking & Holding Cells]~s~ Active inmates under guard.");
        }
    }

    private void AddStaff(string modelName, Vector3 pos, float heading, string scenario, bool isInmate)
    {
        Model m = new Model(modelName);
        if (!m.IsValid)
            m = new Model(modelName.Contains("sher") ? "s_m_y_sheriff_01" : "s_m_y_cop_01");
        Ped p = World.CreatePed(m, pos, heading);
        if (p != null && p.Exists())
        {
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;
            ownedEntities.Add(p.Handle);
            if (isInmate) Function.Call(Hash.SET_ENABLE_HANDCUFFS, p.Handle, true);
            p.Task.StartScenario(scenario, 0f);
            stationStaff.Add(p);
        }
    }

    private void UpgradeAmbientCop(Ped p)
    {
        int mh = p.Model.Hash;
        bool isVanillaCop = (mh == unchecked((int)0x5E3DA4A4));
        bool isVanillaSher = (mh == unchecked((int)0xB144F9B9));
        if (!isVanillaCop && !isVanillaSher) return;

        string targetName = isVanillaCop ? "s_m_y_atocop" : "s_m_y_atosher";
        Model tm = new Model(targetName);
        if (!tm.IsValid) return;

        Vector3 pos = p.Position;
        float head = p.Heading;
        Vehicle veh = p.IsInVehicle() ? p.CurrentVehicle : null;
        VehicleSeat seat = p.SeatIndex;
        p.Delete();

        Ped np = (veh != null && veh.Exists()) ? veh.CreatePedOnSeat(seat, tm) : World.CreatePed(tm, pos, head);
        if (np != null && np.Exists())
        {
            Function.Call(Hash.SET_PED_AS_COP, np.Handle, true);
            Function.Call(Hash.SET_PED_DEFAULT_COMPONENT_VARIATION, np.Handle);
            Function.Call(Hash.GIVE_WEAPON_TO_PED, np.Handle, 0x5EF9FEC4, 120, false, true);
        }
    }

    private void UpdatePartnerAndBackup(Ped me)
    {
        if (partnerPed != null && partnerPed.Exists() && !partnerPed.IsDead)
        {
            if (me.IsInVehicle())
            {
                Vehicle v = me.CurrentVehicle;
                if (!partnerPed.IsInVehicle(v))
                {
                    Vector3 rightDoor = v.GetOffsetPosition(new Vector3(1.5f, 0.2f, 0f));
                    if (partnerPed.Position.DistanceTo(rightDoor) > 2.8f)
                        partnerPed.Task.RunTo(rightDoor);
                    else
                        partnerPed.SetIntoVehicle(v, VehicleSeat.Passenger);
                }
            }
            else
            {
                if (partnerPed.IsInVehicle()) partnerPed.Task.LeaveVehicle();
                else if (partnerPed.Position.DistanceTo(me.Position) > 4.5f && !partnerPed.IsInCombat)
                    partnerPed.Task.FollowToOffsetFromEntity(me, new Vector3(1.5f, -1.8f, 0f), 2.0f, -1, 1.5f, true);
            }
        }

        for (int i = backupVehicles.Count - 1; i >= 0; i--)
        {
            Vehicle bv = backupVehicles[i];
            if (bv == null || !bv.Exists()) { backupVehicles.RemoveAt(i); continue; }
            if (bv.Model.Hash == unchecked((int)0x1517D4D9)) continue;
            if (bv.Position.DistanceTo(me.Position) < 18f)
            {
                bv.IsSirenActive = false;
                foreach (Ped occ in bv.Occupants)
                {
                    if (occ != null && occ.Exists() && !occ.IsPlayer)
                    {
                        occ.BlockPermanentEvents = true;
                        occ.Task.LeaveVehicle();
                    }
                }
            }
        }

        foreach (Ped bp in backupPeds)
        {
            if (bp == null || !bp.Exists() || bp.IsDead || bp.IsInVehicle()) continue;
            int mh = bp.Model.Hash;
            Vehicle bv = bp.LastVehicle;
            if (bv != null && bv.Exists() && bv.Model.Hash == unchecked((int)0x9DC66994))
            {
                foreach (Ped cuffed in World.GetNearbyPeds(bp, 25f))
                {
                    if (cuffed != null && cuffed.Exists() && !cuffed.IsPlayer && !ownedEntities.Contains(cuffed.Handle) && Function.Call<bool>(Hash.IS_PED_CUFFED, cuffed.Handle))
                    {
                        cuffed.SetIntoVehicle(bv, VehicleSeat.LeftRear);
                        Notification.PostTicker("~b~[Transport Unit]~s~ Prisoner loaded into transport van!", true);
                        break;
                    }
                }
            }
            else if (bv != null && bv.Exists() && (bv.Model.Hash == unchecked((int)0xB12314E0) || bv.Model.Hash == unchecked((int)0xE5A2D6C6)))
            {
                foreach (Vehicle targetV in World.GetNearbyVehicles(bp, 20f))
                {
                    if (targetV != null && targetV.Exists() && targetV != bv && !ownedEntities.Contains(targetV.Handle))
                    {
                        Function.Call(Hash.ATTACH_VEHICLE_TO_TOW_TRUCK, bv.Handle, targetV.Handle, false, 0f, 0f, 0f);
                        Notification.PostTicker("~y~[Tow Truck]~s~ Vehicle hooked up (holding until Code 4).", true);
                        break;
                    }
                }
            }
            else if (mh == unchecked((int)0xB353629E) || mh == unchecked((int)0x4117D39B))
            {
                foreach (Ped dead in World.GetNearbyPeds(bp, 25f))
                {
                    if (dead != null && dead.Exists() && dead.IsDead && !dead.IsPlayer)
                    {
                        if (bp.Position.DistanceTo(dead.Position) > 2.2f) bp.Task.RunTo(dead.Position);
                        else if (mh == unchecked((int)0xB353629E))
                        {
                            dead.Resurrect(); dead.Health = 150; dead.Task.ClearAll();
                            Notification.PostTicker("~g~[EMS Paramedic]~s~ Patient stabilized on scene.", true);
                        }
                        else
                        {
                            dead.Delete();
                            Notification.PostTicker("~b~[Coroner]~s~ Body cleared from scene (holding until Code 4).", true);
                        }
                        break;
                    }
                }
            }
            else if (bp.Position.DistanceTo(me.Position) > 6f && !bp.IsInCombat)
                bp.Task.FollowToOffsetFromEntity(me, new Vector3(2.0f, -2.5f, 0f), 2.2f, -1, 1.5f, true);
        }
    }
    private void OnTick(object sender, EventArgs e)
    {
        pool.Process();
        Ped me = Game.Player.Character;
        if (me == null || !me.Exists()) return;

        if (!announced)
        {
            announced = true;
            Notification.PostTicker("~b~[MRPD + Tactical Locker + Backup/EMS]~s~ Active! Tap ~y~F7~s~ for Dispatch/Locker/Garage.", true);
        }

        bool f7Down = ((GetAsyncKeyState(0x76) & 0x8000) != 0) || Function.Call<bool>(Hash.IS_DISABLED_CONTROL_PRESSED, 0, 168) || Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, 168);
        if (f7Down && !f7WasDown) mainMenu.Visible = !mainMenu.Visible;
        f7WasDown = f7Down;

        if (pool.AreAnyVisible)
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 80, true);

        DrawStationMarkers(me);

        if (Math.Sign(nextScan - Game.GameTime) == 1) return;
        nextScan = Game.GameTime + 450;

        UpdateStationAndMarkers(me);
        UpdatePartnerAndBackup(me);

        Vehicle myCar = me.IsInVehicle() ? me.CurrentVehicle : me.LastVehicle;
        bool lightsOn = myCar != null && myCar.Exists() && myCar.IsSirenActive;
        bool gunThreat = false;
        Vector3 threatPos = me.Position;

        foreach (Vehicle v in World.GetNearbyVehicles(me, 55f))
        {
            if (v == null || !v.Exists() || v == myCar || ownedEntities.Contains(v.Handle)) continue;
            Ped drv = v.Driver;
            if (drv == null || !drv.Exists() || drv.IsPlayer) continue;
            int drvType = Function.Call<int>(Hash.GET_PED_TYPE, drv.Handle);
            bool isAmb = v.Model.Hash == unchecked((int)0x45D566D0);
            if ((drvType == 6 || isAmb) && v.IsSirenActive)
            {
                foreach (Ped occ in v.Occupants)
                    if (occ != null && occ.Exists() && !occ.IsPlayer) occ.Delete();
                v.Delete();
                continue;
            }
            if (lightsOn && drvType != 6 && v.Position.DistanceTo(me.Position) > 5f && v.Position.DistanceTo(me.Position) < 22f)
                Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, drv.Handle, v.Handle, 27, 1100);
        }

        Ped[] peds = World.GetNearbyPeds(me, 75f);
        foreach (Ped p in peds)
        {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer || ownedEntities.Contains(p.Handle)) continue;
            int pType = Function.Call<int>(Hash.GET_PED_TYPE, p.Handle);
            uint wep = Function.Call<uint>(Hash.GET_SELECTED_PED_WEAPON, p.Handle);
            if (pType != 6 && IsGun(wep) && (p.IsInCombat || p.IsShooting))
            {
                gunThreat = true;
                threatPos = p.Position;
            }
        }

        foreach (Ped p in peds)
        {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer || ownedEntities.Contains(p.Handle)) continue;
            int h = p.Handle;
            int st = aiState.ContainsKey(h) ? (int)aiState[h] : 0;
            int pType = Function.Call<int>(Hash.GET_PED_TYPE, h);
            uint w = Function.Call<uint>(Hash.GET_SELECTED_PED_WEAPON, h);

            if (pType == 6)
            {
                int mh = p.Model.Hash;
                if (mh == unchecked((int)0x5E3DA4A4) || mh == unchecked((int)0xB144F9B9))
                {
                    UpgradeAmbientCop(p);
                    continue;
                }
                Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, h, 46, false);
                Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, h, 0, true);
                Function.Call(Hash.SET_PED_COMBAT_MOVEMENT, h, 2);
                if (st != 7)
                {
                    aiState[h] = 7;
                    p.Armor = 100;
                    if (IsSwat(p))
                    {
                        Function.Call(Hash.SET_PED_ACCURACY, h, 65);
                        if (!IsGun(w)) Function.Call(Hash.GIVE_WEAPON_TO_PED, h, 0x83BF0278, 240, false, true);
                    }
                    else
                    {
                        Function.Call(Hash.SET_PED_ACCURACY, h, 45);
                        if (!gunThreat && !p.IsInVehicle())
                            Function.Call(Hash.GIVE_WEAPON_TO_PED, h, 0x3656C8C1, 100, false, true);
                    }
                }
                else if (gunThreat && !IsGun(w))
                    Function.Call(Hash.GIVE_WEAPON_TO_PED, h, 0x5EF9FEC4, 120, false, true);
                continue;
            }

            if (st == 2) continue;
            bool stunned = Function.Call<bool>(Hash.IS_PED_BEING_STUNNED, h, 0);
            bool aimedAt = !p.IsInVehicle() && me.IsAiming && Function.Call<bool>(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player.Handle, h) && p.Position.DistanceTo(me.Position) < 14f;
            if (!p.IsInVehicle() && !IsGun(w) && (stunned || (aimedAt && !gunThreat)))
            {
                aiState[h] = 2; p.IsPersistent = true; p.BlockPermanentEvents = true; p.Task.ClearAll();
                Function.Call(Hash.REQUEST_ANIM_DICT, "random@arrests@busted");
                p.Task.PlayAnimation("random@arrests@busted", "idle_a", 8f, -1, AnimationFlags.Loop);
                continue;
            }
            if (IsGun(w))
            {
                Function.Call(Hash.SET_PED_ACCURACY, h, 30);
                Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, h, 0, true);
                Function.Call(Hash.SET_PED_COMBAT_MOVEMENT, h, 2);
                continue;
            }
            if (gunThreat && p.Position.DistanceTo(threatPos) < 35f && !p.IsInVehicle())
            {
                if (st != 1) { aiState[h] = 1; p.BlockPermanentEvents = true; p.Task.ClearAll(); Function.Call(Hash.TASK_COWER, h, -1); }
            }
            else if (st == 1)
            {
                aiState[h] = 0; p.BlockPermanentEvents = false; p.Task.ClearAll(); Function.Call(Hash.TASK_WANDER_STANDARD, h, 10f, 10);
            }
            else Function.Call(Hash.SET_PED_FLEE_ATTRIBUTES, h, 0, false);
        }
    }
}
    private void OnTick(object sender, EventArgs e)
    {
        pool.Process();
        Ped me = Game.Player.Character;
        if (me == null || !me.Exists()) return;

        if (!announced)
        {
            announced = true;
            Notification.PostTicker("~b~[MRPD + Tactical Locker + Backup/EMS]~s~ Active! Tap ~y~F7~s~ for Dispatch/Locker/Garage.", true);
        }

        bool f7Down = ((GetAsyncKeyState(0x76) & 0x8000) != 0) || Function.Call<bool>(Hash.IS_DISABLED_CONTROL_PRESSED, 0, 168) || Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, 168);
        if (f7Down && !f7WasDown) mainMenu.Visible = !mainMenu.Visible;
        f7WasDown = f7Down;

        if (pool.AreAnyVisible)
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 80, true);

        DrawStationMarkers(me);

        if (Math.Sign(nextScan - Game.GameTime) == 1) return;
        nextScan = Game.GameTime + 450;

        UpdateStationAndMarkers(me);
        UpdatePartnerAndBackup(me);

        Vehicle myCar = me.IsInVehicle() ? me.CurrentVehicle : me.LastVehicle;
        bool lightsOn = myCar != null && myCar.Exists() && myCar.IsSirenActive;
        bool gunThreat = false;
        Vector3 threatPos = me.Position;

        foreach (Vehicle v in World.GetNearbyVehicles(me, 55f))
        {
            if (v == null || !v.Exists() || v == myCar || ownedEntities.Contains(v.Handle)) continue;
            Ped drv = v.Driver;
            if (drv == null || !drv.Exists() || drv.IsPlayer) continue;
            int drvType = Function.Call<int>(Hash.GET_PED_TYPE, drv.Handle);
            bool isAmb = v.Model.Hash == unchecked((int)0x45D566D0);
            if ((drvType == 6 || isAmb) && v.IsSirenActive)
            {
                foreach (Ped occ in v.Occupants)
                    if (occ != null && occ.Exists() && !occ.IsPlayer) occ.Delete();
                v.Delete();
                continue;
            }
            if (lightsOn && drvType != 6 && v.Position.DistanceTo(me.Position) > 5f && v.Position.DistanceTo(me.Position) < 22f)
                Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, drv.Handle, v.Handle, 27, 1100);
        }

        Ped[] peds = World.GetNearbyPeds(me, 75f);
        foreach (Ped p in peds)
        {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer || ownedEntities.Contains(p.Handle)) continue;
            int pType = Function.Call<int>(Hash.GET_PED_TYPE, p.Handle);
            uint wep = Function.Call<uint>(Hash.GET_SELECTED_PED_WEAPON, p.Handle);
            if (pType != 6 && IsGun(wep) && (p.IsInCombat || p.IsShooting))
            {
                gunThreat = true;
                threatPos = p.Position;
            }
        }

        foreach (Ped p in peds)
        {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer || ownedEntities.Contains(p.Handle)) continue;
            int h = p.Handle;
            int st = aiState.ContainsKey(h) ? (int)aiState[h] : 0;
            int pType = Function.Call<int>(Hash.GET_PED_TYPE, h);
            uint w = Function.Call<uint>(Hash.GET_SELECTED_PED_WEAPON, h);

            if (pType == 6)
            {
                int mh = p.Model.Hash;
                if (mh == unchecked((int)0x5E3DA4A4) || mh == unchecked((int)0xB144F9B9))
                {
                    UpgradeAmbientCop(p);
                    continue;
                }
                Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, h, 46, false);
                Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, h, 0, true);
                Function.Call(Hash.SET_PED_COMBAT_MOVEMENT, h, 2);
                if (st != 7)
                {
                    aiState[h] = 7;
                    p.Armor = 100;
                    if (IsSwat(p))
                    {
                        Function.Call(Hash.SET_PED_ACCURACY, h, 65);
                        if (!IsGun(w)) Function.Call(Hash.GIVE_WEAPON_TO_PED, h, 0x83BF0278, 240, false, true);
                    }
                    else
                    {
                        Function.Call(Hash.SET_PED_ACCURACY, h, 45);
                        if (!gunThreat && !p.IsInVehicle())
                            Function.Call(Hash.GIVE_WEAPON_TO_PED, h, 0x3656C8C1, 100, false, true);
                    }
                }
                else if (gunThreat && !IsGun(w))
                    Function.Call(Hash.GIVE_WEAPON_TO_PED, h, 0x5EF9FEC4, 120, false, true);
                continue;
            }

            if (st == 2) continue;
            bool stunned = Function.Call<bool>(Hash.IS_PED_BEING_STUNNED, h, 0);
            bool aimedAt = !p.IsInVehicle() && me.IsAiming && Function.Call<bool>(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player.Handle, h) && p.Position.DistanceTo(me.Position) < 14f;
            if (!p.IsInVehicle() && !IsGun(w) && (stunned || (aimedAt && !gunThreat)))
            {
                aiState[h] = 2; p.IsPersistent = true; p.BlockPermanentEvents = true; p.Task.ClearAll();
                Function.Call(Hash.REQUEST_ANIM_DICT, "random@arrests@busted");
                p.Task.PlayAnimation("random@arrests@busted", "idle_a", 8f, -1, AnimationFlags.Loop);
                continue;
            }
            if (IsGun(w))
            {
                Function.Call(Hash.SET_PED_ACCURACY, h, 30);
                Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, h, 0, true);
                Function.Call(Hash.SET_PED_COMBAT_MOVEMENT, h, 2);
                continue;
            }
            if (gunThreat && p.Position.DistanceTo(threatPos) < 35f && !p.IsInVehicle())
            {
                if (st != 1) { aiState[h] = 1; p.BlockPermanentEvents = true; p.Task.ClearAll(); Function.Call(Hash.TASK_COWER, h, -1); }
            }
            else if (st == 1)
            {
                aiState[h] = 0; p.BlockPermanentEvents = false; p.Task.ClearAll(); Function.Call(Hash.TASK_WANDER_STANDARD, h, 10f, 10);
            }
            else Function.Call(Hash.SET_PED_FLEE_ATTRIBUTES, h, 0, false);
        }
    }
}
