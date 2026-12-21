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
    private NativeMenu backupMenu = new NativeMenu("DISPATCH BACKUP", "REALISTIC UNITS & EMS");
    private NativeMenu lockerMenu = new NativeMenu("LOCKER ROOM", "UNIFORMS, VESTS & PARTNER");
    private NativeMenu armoryMenu = new NativeMenu("MRPD ARMORY", "TACTICAL WEAPONS & GEAR");
    private NativeMenu garageMenu = new NativeMenu("FLEET GARAGE", "VEHICLES & LIVERIES");

    private Hashtable aiState = new Hashtable();
    private HashSet<int> ownedEntities = new HashSet<int>();
    private List<Vehicle> backupVehicles = new List<Vehicle>();
    private List<Ped> backupPeds = new List<Ped>();
    private List<Ped> stationStaff = new List<Ped>();

    private int nextScan = 0, uniformPreset = 0, vestStyle = 1, beltStyle = 0, hatStyle = 0, facePreset = 0, hairPreset = 2;
    private bool announced = false, stationReady = false, interiorLoaded = false, f9WasDown = false;
    private Ped partnerPed = null;
    private Vehicle deptCar = null;

    private readonly Vector3 mrpdCenter = new Vector3(445.0f, -985.0f, 30.7f);
    private readonly Vector3 supSpot = new Vector3(447.8f, -973.2f, 30.7f);
    private readonly Vector3 armorySpot = new Vector3(452.3f, -980.1f, 30.7f);
    private readonly Vector3 lockerSpot = new Vector3(450.1f, -992.5f, 30.7f);
    private readonly Vector3 garageSpot = new Vector3(453.5f, -1017.8f, 28.4f);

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

        AddBackupBtn("Request Local LSPD Patrol Backup (Code 3)", "2 LSPD Officers arrive, park behind you & hold scene.", VehicleHash.Police3, PedHash.Cop01SMY, false, false);
        AddBackupBtn("Request Sheriff Deputy Backup (Code 3)", "2 Sheriff Deputies respond in Granger SUV.", VehicleHash.Sheriff2, PedHash.Sheriff01SMY, false, false);
        AddBackupBtn("Request Field Supervisor (Lieutenant)", "Supervisor arrives on scene with clipboard & debriefs.", VehicleHash.Police4, PedHash.Cop01SMY, false, true);
        AddBackupBtn("Request SWAT Tactical Team (NOOSE)", "4 Heavily armored SWAT operators with Carbine Rifles.", VehicleHash.Riot, PedHash.Swat01SMY, false, false);
        AddBackupBtn("Request EMS Ambulance (Paramedics)", "Paramedics arrive, revive downed peds & hold until Code 4.", VehicleHash.Ambulance, PedHash.Paramedic01SMM, true, false);
        AddBackupBtn("Request Coroner Van (Fatal Scene)", "Coroners arrive in Speedo van, exit & clear fatal scenes.", VehicleHash.Speedo, PedHash.Scientist01SMM, true, false);

        var itemCode4 = new NativeItem("~g~Call Code 4 (Dismiss All Backup & EMS)~s~", "Orders all responding units & EMS to pack up and leave scene.");
        itemCode4.Activated += (s, e) => DismissAllBackup();
        backupMenu.Add(itemCode4);

        AddLockerBtn("Switch Character to Custom MP Male", () => { Game.Player.ChangeModel(new Model(PedHash.FreemodeMale01)); ApplyUniform(Game.Player.Character); });
        AddLockerBtn("Switch Character to Custom MP Female", () => { Game.Player.ChangeModel(new Model(PedHash.FreemodeFemale01)); ApplyUniform(Game.Player.Character); });
        AddLockerBtn("Cycle Agency Uniform (LSPD / Sheriff / SAHP / SWAT / Detective)", () => { uniformPreset = (uniformPreset + 1) % 6; ApplyUniform(Game.Player.Character); });
        AddLockerBtn("Cycle Body Armor & Tactical Vest", () => { vestStyle = (vestStyle + 1) % 5; ApplyUniform(Game.Player.Character); });
        AddLockerBtn("Cycle Duty Belt, Holster & Radio Gear", () => { beltStyle = (beltStyle + 1) % 4; ApplyUniform(Game.Player.Character); });
        AddLockerBtn("Cycle Police Cap / Sheriff Hat / SWAT Helmet", () => { hatStyle = (hatStyle + 1) % 5; ApplyUniform(Game.Player.Character); });
        AddLockerBtn("Cycle Character Face & Hair", () => { facePreset = (facePreset + 1) % 8; hairPreset = (hairPreset + 1) % 10; ApplyUniform(Game.Player.Character); });
        AddLockerBtn("Spawn Custom Partner (Matches Your Uniform & Vest)", () => SpawnCustomPartner(false));
        AddLockerBtn("Spawn K9 Police Dog Partner", () => SpawnCustomPartner(true));
        AddLockerBtn("Dismiss Partner", () => { if (partnerPed != null && partnerPed.Exists()) partnerPed.Delete(); partnerPed = null; });

        AddArmoryBtn("Equip Full Duty Belt + Rifle + 100% Armor", 0, 0);
        AddArmoryBtn("Combat Pistol (9mm Duty Sidearm)", 0x5EF9FEC4, 180);
        AddArmoryBtn("Stun Gun (X26 Taser)", 0x3656C8C1, 100);
        AddArmoryBtn("Carbine Rifle (M4 Patrol Rifle)", 0x83BF0278, 300);
        AddArmoryBtn("Pump Shotgun (Beanbag / Buckshot)", 0x1D073A89, 80);
        AddArmoryBtn("Nightstick & Duty Flashlight", 0x678B81B1, 1);

        AddFleetBtn("LSPD Stanier Cruiser", VehicleHash.Police);
        AddFleetBtn("LSPD Buffalo Interceptor", VehicleHash.Police2);
        AddFleetBtn("LSPD Torrence Interceptor", VehicleHash.Police3);
        AddFleetBtn("Unmarked Detective Cruiser", VehicleHash.Police4);
        AddFleetBtn("SAHP Police Motorcycle", VehicleHash.Policeb);
        AddFleetBtn("Sheriff Cruiser", VehicleHash.Sheriff);
        AddFleetBtn("Sheriff Granger SUV", VehicleHash.Sheriff2);
        AddFleetBtn("SWAT Riot BearCat", VehicleHash.Riot);
        AddFleetBtn("EMS Ambulance", VehicleHash.Ambulance);

        var itemLiv = new NativeItem("Cycle Vehicle Livery (Department Skin)", "Switches livery/decals on your current patrol vehicle.");
        itemLiv.Activated += (s, e) =>
        {
            Vehicle v = Game.Player.Character.IsInVehicle() ? Game.Player.Character.CurrentVehicle : deptCar;
            if (v != null && v.Exists())
            {
                int count = Function.Call< int >(Hash.GET_VEHICLE_LIVERY_COUNT, v.Handle);
                if (count > 0)
                {
                    int cur = Function.Call< int >(Hash.GET_VEHICLE_LIVERY, v.Handle);
                    int next = (cur + 1) % count;
                    Function.Call(Hash.SET_VEHICLE_LIVERY, v.Handle, next);
                    Notification.PostTicker("~b~[Fleet Garage]~s~ Livery changed to #" + (next + 1) + " of " + count, true);
                }
                else Notification.PostTicker("~y~[Fleet Garage]~s~ This vehicle model has 1 built-in livery.", true);
            }
        };
        garageMenu.Add(itemLiv);
    }
    private void AddBackupBtn(string title, string desc, VehicleHash vHash, PedHash pHash, bool isEms, bool isSup)
    {
        var item = new NativeItem(title, desc);
        item.Activated += (s, e) => SpawnBackupUnit(title, vHash, pHash, isEms, isSup);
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

    private void AddFleetBtn(string title, VehicleHash vHash)
    {
        var item = new NativeItem(title, "Deploy vehicle in MRPD Garage or curbside.");
        item.Activated += (s, e) =>
        {
            if (deptCar != null && deptCar.Exists()) deptCar.Delete();
            Ped me = Game.Player.Character;
            Vector3 pos = (me.Position.DistanceTo(mrpdCenter) < 60f) ? garageSpot : me.GetOffsetPosition(new Vector3(0f, 5.5f, 0f));
            deptCar = World.CreateVehicle(new Model(vHash), pos, me.Heading);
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

    private void ApplyUniform(Ped p)
    {
        if (p == null || !p.Exists()) return;
        int h = p.Handle;
        bool isFemale = (p.Model.Hash == unchecked((int)0x9C9EFFD8));
        string[] names = { "LSPD Short Sleeve", "LSPD Long Sleeve", "Sheriff Khaki/Green", "SAHP Highway Patrol", "NOOSE SWAT Tactical", "Detective Suit" };
        int[] tops = { 55, 53, 26, 50, 50, 4 };
        int[] topTex = { 0, 0, 1, 0, 1, 0 };
        int[] arms = { 0, 11, 11, 11, 17, 4 };
        int[] pants = { 31, 31, 25, 33, 87, 10 };
        int[] pantTex = { 0, 0, 1, 0, 0, 0 };
        int[] vests = { 0, 10, 11, 12, 16 };
        int[] belts = { 58, 122, 129, 15 };
        int[] hats = { -1, 46, 13, 10, 39 };

        Function.Call(Hash.SET_PED_HEAD_BLEND_DATA, h, facePreset, facePreset, 0, facePreset, facePreset, 0, 0.5f, 0.5f, 0f, false);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 2, hairPreset, 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 3, isFemale ? 14 : arms[uniformPreset], 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 4, pants[uniformPreset], pantTex[uniformPreset], 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 6, 24, 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 8, belts[beltStyle], 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 9, vests[vestStyle], vestStyle == 2 ? 1 : 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 11, tops[uniformPreset], topTex[uniformPreset], 0);

        if (hats[hatStyle] == -1) Function.Call(Hash.CLEAR_PED_PROP, h, 0);
        else Function.Call(Hash.SET_PED_PROP_INDEX, h, 0, hats[hatStyle], uniformPreset == 2 ? 1 : 0, true);

        if (p == Game.Player.Character)
            Notification.PostTicker("~b~[Locker]~s~ Outfit: ~y~" + names[uniformPreset] + "~s~ | Vest #" + vestStyle + " | Belt #" + (beltStyle + 1), true);
    }
    private void SpawnCustomPartner(bool isK9)
    {
        if (partnerPed != null && partnerPed.Exists()) partnerPed.Delete();
        Ped me = Game.Player.Character;
        PedHash h = isK9 ? PedHash.Rottweiler : (me.Model.Hash == unchecked((int)0x9C9EFFD8) ? PedHash.FreemodeFemale01 : PedHash.FreemodeMale01);
        partnerPed = World.CreatePed(new Model(h), me.GetOffsetPosition(new Vector3(1.5f, 1.5f, 0f)), me.Heading);
        if (partnerPed != null && partnerPed.Exists())
        {
            partnerPed.IsPersistent = true;
            partnerPed.BlockPermanentEvents = true;
            ownedEntities.Add(partnerPed.Handle);
            partnerPed.Armor = 100;
            Function.Call(Hash.SET_PED_AS_COP, partnerPed.Handle, true);
            if (!isK9)
            {
                facePreset = (facePreset + 2) % 8;
                ApplyUniform(partnerPed);
                facePreset = (facePreset + 6) % 8;
                Function.Call(Hash.GIVE_WEAPON_TO_PED, partnerPed.Handle, 0x5EF9FEC4, 180, false, true);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, partnerPed.Handle, 0x83BF0278, 240, false, false);
            }
            if (me.IsInVehicle()) partnerPed.SetIntoVehicle(me.CurrentVehicle, VehicleSeat.Passenger);
            Notification.PostTicker(isK9 ? "~b~[K9 Unit]~s~ Police K9 partner deployed!" : "~b~[Partner]~s~ Custom partner deployed in matching uniform!", true);
        }
    }

    private void SpawnBackupUnit(string label, VehicleHash vHash, PedHash pHash, bool isEms, bool isSup)
    {
        Ped me = Game.Player.Character;
        Vector3 spawnPos = me.GetOffsetPosition(new Vector3(0f, -55f, 0f));
        OutputArgument outPos = new OutputArgument();
        OutputArgument outHead = new OutputArgument();
        if (Function.Call< bool >(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING, spawnPos.X, spawnPos.Y, spawnPos.Z, outPos, outHead, 1, 3.0f, 0))
            spawnPos = outPos.GetResult< Vector3 >();

        Vehicle bv = World.CreateVehicle(new Model(vHash), spawnPos, outHead.GetResult< float >());
        if (bv == null || !bv.Exists()) return;
        bv.PlaceOnGround();
        bv.IsPersistent = true;
        bv.IsSirenActive = true;
        ownedEntities.Add(bv.Handle);
        backupVehicles.Add(bv);

        int seats = (vHash == VehicleHash.Riot) ? 3 : (isSup ? 0 : 1);
        for (int i = -1; i <= seats; i++)
        {
            Ped bp = bv.CreatePedOnSeat((VehicleSeat)i, new Model(pHash));
            if (bp != null && bp.Exists())
            {
                bp.IsPersistent = true;
                bp.Armor = 100;
                ownedEntities.Add(bp.Handle);
                backupPeds.Add(bp);
                if (!isEms)
                {
                    Function.Call(Hash.SET_PED_AS_COP, bp.Handle, true);
                    uint wep = (vHash == VehicleHash.Riot) ? 0x83BF0278u : 0x5EF9FEC4u;
                    Function.Call(Hash.GIVE_WEAPON_TO_PED, bp.Handle, wep, 240, false, true);
                }
                if (i == -1)
                {
                    Vector3 parkTarget = me.GetOffsetPosition(new Vector3(2.2f, -10f, 0f));
                    Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD, bp.Handle, bv.Handle, parkTarget.X, parkTarget.Y, parkTarget.Z, 18f, 0, bv.Model.Hash, 786468, 4.0f, true);
                }
            }
        }
        Notification.PostTicker("~b~[Dispatch]~s~ " + label + " en route (holds scene until Code 4).", true);
    }

    private void DismissAllBackup()
    {
        foreach (Vehicle v in backupVehicles)
        {
            if (v != null && v.Exists())
            {
                v.IsSirenActive = false;
                v.IsPersistent = false;
                Ped drv = null;
                foreach (Ped p in backupPeds)
                {
                    if (p != null && p.Exists())
                    {
                        p.BlockPermanentEvents = false;
                        p.IsPersistent = false;
                        p.Task.ClearAll();
                        if (drv == null) { drv = p; p.SetIntoVehicle(v, VehicleSeat.Driver); }
                        else if (v.IsSeatFree(VehicleSeat.Passenger)) p.SetIntoVehicle(v, VehicleSeat.Passenger);
                        else p.Delete();
                    }
                }
                if (drv != null && drv.Exists())
                    Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, drv.Handle, v.Handle, 18f, 786603);
            }
        }
        backupPeds.Clear();
        backupVehicles.Clear();
        Notification.PostTicker("~g~[Dispatch Code 4]~s~ All backup, EMS & Coroner units dismissed!", true);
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
    private void PopulateMRPD()
    {
        Ped me = Game.Player.Character;
        Function.Call(Hash.REQUEST_IPL, "v_int_40");
        foreach (int dh in copDoors)
            Function.Call(Hash.SET_STATE_OF_CLOSEST_DOOR_OF_TYPE, dh, me.Position.X, me.Position.Y, me.Position.Z, false, 0f, false);

        if (me.Position.DistanceTo(mrpdCenter) > 65f) { interiorLoaded = false; return; }

        if (!interiorLoaded)
        {
            interiorLoaded = true;
            int interior = Function.Call< int >(Hash.GET_INTERIOR_AT_COORDS, mrpdCenter.X, mrpdCenter.Y, mrpdCenter.Z);
            if (interior != 0) Function.Call(Hash.SET_INTERIOR_ACTIVE, interior, true);
        }

        if (!stationReady || stationStaff.Count == 0 || !stationStaff[0].Exists())
        {
            stationReady = true;
            stationStaff.Clear();
            AddStaff(PedHash.Cop01SMY, new Vector3(441.2f, -978.9f, 30.7f), 180f, "WORLD_HUMAN_CLIPBOARD");
            AddStaff(PedHash.Cop01SMY, new Vector3(448.6f, -973.2f, 30.7f), 180f, "WORLD_HUMAN_CLIPBOARD");
            AddStaff(PedHash.Cop01SFY, new Vector3(453.2f, -980.1f, 30.7f), 90f, "WORLD_HUMAN_GUARD_STAND");
            AddStaff(PedHash.CiaSec01SMM, new Vector3(440.5f, -993.8f, 30.7f), 0f, "WORLD_HUMAN_STAND_IMPATIENT");
            AddStaff(PedHash.Sheriff01SMY, new Vector3(447.2f, -988.5f, 30.7f), 270f, "WORLD_HUMAN_COP_IDLES");
            AddStaff(PedHash.Cop01SMY, new Vector3(461.5f, -989.2f, 24.9f), 90f, "WORLD_HUMAN_GUARD_STAND");
        }

        World.DrawMarker(MarkerType.VerticalCylinder, supSpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.1f, 1.1f, 0.8f), Color.FromArgb(160, 30, 144, 255));
        World.DrawMarker(MarkerType.VerticalCylinder, armorySpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.1f, 1.1f, 0.8f), Color.FromArgb(160, 255, 165, 0));
        World.DrawMarker(MarkerType.VerticalCylinder, lockerSpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.1f, 1.1f, 0.8f), Color.FromArgb(160, 180, 90, 255));
        World.DrawMarker(MarkerType.VerticalCylinder, garageSpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.8f, 1.8f, 0.8f), Color.FromArgb(160, 50, 205, 50));

        if (me.Position.DistanceTo(supSpot) < 1.6f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) for ~b~Supervisor & Dispatch Menu~s~.");
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) { me.Health = me.MaxHealth; me.Armor = 100; mainMenu.Visible = true; }
        }
        else if (me.Position.DistanceTo(lockerSpot) < 1.6f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to open ~p~Locker Room & Partner Menu~s~.");
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) lockerMenu.Visible = true;
        }
        else if (me.Position.DistanceTo(armorySpot) < 1.6f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to open ~y~MRPD Armory~s~.");
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) armoryMenu.Visible = true;
        }
        else if (me.Position.DistanceTo(garageSpot) < 2.2f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to open ~g~Fleet Garage & Liveries~s~.");
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) garageMenu.Visible = true;
        }
    }

    private void AddStaff(PedHash hash, Vector3 pos, float heading, string scenario)
    {
        Ped p = World.CreatePed(new Model(hash), pos, heading);
        if (p != null && p.Exists())
        {
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;
            ownedEntities.Add(p.Handle);
            p.Task.StartScenario(scenario, 0f);
            stationStaff.Add(p);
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
                    if (partnerPed.Position.DistanceTo(v.Position) < 12f)
                        partnerPed.Task.EnterVehicle(v, VehicleSeat.Passenger);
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
            if (mh == unchecked((int)0xB353629E) || mh == unchecked((int)0x4117D39B))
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
            Notification.PostTicker("~b~[MRPD + Custom Backup/EMS + Locker]~s~ Active! Tap ~y~F9~s~ for Dispatch/Locker/Garage.", true);
        }

        bool f9Down = (GetAsyncKeyState(0x78) & 0x8000) != 0;
        if (f9Down && !f9WasDown) mainMenu.Visible = !mainMenu.Visible;
        f9WasDown = f9Down;

        if (pool.AreAnyVisible)
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 80, true);

        PopulateMRPD();

        if (Math.Sign(nextScan - Game.GameTime) == 1) return;
        nextScan = Game.GameTime + 450;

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
            int drvType = Function.Call< int >(Hash.GET_PED_TYPE, drv.Handle);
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
            int pType = Function.Call< int >(Hash.GET_PED_TYPE, p.Handle);
            uint wep = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, p.Handle);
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
            int pType = Function.Call< int >(Hash.GET_PED_TYPE, h);
            uint w = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, h);

            if (pType == 6)
            {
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
            bool stunned = Function.Call< bool >(Hash.IS_PED_BEING_STUNNED, h, 0);
            bool aimedAt = !p.IsInVehicle() && me.IsAiming && Function.Call< bool >(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player.Handle, h) && p.Position.DistanceTo(me.Position) < 14f;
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
