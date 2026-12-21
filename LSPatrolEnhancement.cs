using System;
using System.Collections;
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
    private NativeMenu stationMenu = new NativeMenu("MRPD STATION", "LOCKER, ARMORY, GARAGE & PARTNER");
    private NativeMenu lockerMenu = new NativeMenu("LOCKER ROOM", "UNIFORMS, VESTS, BELTS & LOOKS");
    private NativeMenu armoryMenu = new NativeMenu("MRPD ARMORY", "WEAPONS & TACTICAL GEAR");
    private NativeMenu garageMenu = new NativeMenu("POLICE GARAGE", "DEPARTMENT FLEET");
    private NativeMenu partnerMenu = new NativeMenu("PATROL PARTNER", "HUMAN & K9 BACKUP");

    private Hashtable aiState = new Hashtable();
    private int nextScan = 0, shirtIdx = 0, vestIdx = 0, beltIdx = 0, hatIdx = 0, faceIdx = 0, hairIdx = 0, rankIdx = 0;
    private bool announced = false, stationPopulated = false, f9WasDown = false;
    private Ped supPed = null, armoryPed = null, partnerPed = null;
    private Vehicle deptCar = null;

    private readonly Vector3 mrpdCenter = new Vector3(445.0f, -985.0f, 30.7f);
    private readonly Vector3 supSpot = new Vector3(447.8f, -973.2f, 30.7f);
    private readonly Vector3 armorySpot = new Vector3(452.3f, -980.1f, 30.7f);
    private readonly Vector3 lockerSpot = new Vector3(450.1f, -992.5f, 30.7f);
    private readonly Vector3 garageSpot = new Vector3(446.8f, -1018.5f, 28.6f);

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
        pool.Add(stationMenu);
        pool.Add(lockerMenu);
        pool.Add(armoryMenu);
        pool.Add(garageMenu);
        pool.Add(partnerMenu);

        stationMenu.AddSubMenu(lockerMenu);
        stationMenu.AddSubMenu(armoryMenu);
        stationMenu.AddSubMenu(garageMenu);
        stationMenu.AddSubMenu(partnerMenu);

        AddLockerAction("Switch to Custom MP Male Officer", "Enables full shirt, vest, belt, rank & face customization.", () =>
        {
            Game.Player.ChangeModel(new Model(PedHash.FreemodeMale01));
            ApplyCustomOutfit();
        });
        AddLockerAction("Switch to Custom MP Female Officer", "Enables full female uniform, vest, belt & hair customization.", () =>
        {
            Game.Player.ChangeModel(new Model(PedHash.FreemodeFemale01));
            ApplyCustomOutfit();
        });
        AddLockerAction("Cycle Uniform Preset (LSPD / Sheriff / SAHP / SWAT)", "Cycles LSPD Short/Long Sleeve, Sheriff Khaki/Green, SAHP & Tactical.", () =>
        {
            shirtIdx = (shirtIdx + 1) % 6;
            ApplyCustomOutfit();
        });
        AddLockerAction("Cycle Body Armor / Tactical Vest", "None -> LSPD Patrol Vest -> Sheriff Vest -> Heavy SWAT Carrier.", () =>
        {
            vestIdx = (vestIdx + 1) % 5;
            ApplyCustomOutfit();
        });
        AddLockerAction("Cycle Duty Belt, Holster & Radio Gear", "Switches duty belt, drop-leg holster, handcuff pouch & mic.", () =>
        {
            beltIdx = (beltIdx + 1) % 5;
            ApplyCustomOutfit();
        });
        AddLockerAction("Cycle Rank Stripes / Department Decals", "Officer -> Senior -> Corporal -> Sergeant -> Lieutenant.", () =>
        {
            rankIdx = (rankIdx + 1) % 5;
            ApplyCustomOutfit();
        });
        AddLockerAction("Cycle Police Hat / Cap / Helmet", "No Hat -> LSPD Cap -> Campaign Hat -> Sheriff Hat -> SWAT Helmet.", () =>
        {
            hatIdx = (hatIdx + 1) % 5;
            ApplyCustomOutfit();
        });
        AddLockerAction("Cycle Character Face & Hair", "Customize officer face preset and hairstyle.", () =>
        {
            faceIdx = (faceIdx + 1) % 8;
            hairIdx = (hairIdx + 1) % 10;
            ApplyCustomOutfit();
        });
        AddLockerAction("Quick Preset: Improved Vanilla LSPD Ped", "Switches directly to your modded LSPD male cop ped.", () =>
        {
            Game.Player.ChangeModel(new Model(PedHash.Cop01SMY));
        });
        AddLockerAction("Quick Preset: Blaine County Sheriff Ped", "Switches directly to Sheriff deputy ped.", () =>
        {
            Game.Player.ChangeModel(new Model(PedHash.Sheriff01SMY));
        });

        AddArmoryItem("Full Patrol Loadout + 100% Armor", 0, 0);
        AddArmoryItem("Sign Out: Stun Gun (Taser)", 0x3656C8C1, 100);
        AddArmoryItem("Sign Out: Combat Pistol (9mm)", 0x5EF9FEC4, 150);
        AddArmoryItem("Sign Out: Carbine Rifle (AR-15)", 0x83BF0278, 240);
        AddArmoryItem("Sign Out: Pump Shotgun", 0x1D073A89, 60);
        AddArmoryItem("Sign Out: Heavy Sniper / Marksman", 0xC734385A, 40);
        AddArmoryItem("Sign Out: Nightstick & Duty Flashlight", 0x678B81B1, 1);

        AddGarageCar("LSPD Patrol Cruiser", VehicleHash.Police);
        AddGarageCar("LSPD Buffalo Interceptor", VehicleHash.Police2);
        AddGarageCar("LSPD Torrence Interceptor", VehicleHash.Police3);
        AddGarageCar("Unmarked Detective Cruiser", VehicleHash.Police4);
        AddGarageCar("SAHP Police Motorcycle", VehicleHash.Policeb);
        AddGarageCar("Sheriff Patrol Cruiser", VehicleHash.Sheriff);
        AddGarageCar("Sheriff Granger SUV", VehicleHash.Sheriff2);
        AddGarageCar("Park Ranger SUV", VehicleHash.Pranger);
        AddGarageCar("SWAT Riot BearCat", VehicleHash.Riot);
        AddGarageCar("Police Maverick Helicopter", VehicleHash.Polmav);

        AddPartnerBtn("Spawn LSPD Patrol Partner", PedHash.Cop01SMY, 0x5EF9FEC4);
        AddPartnerBtn("Spawn Sheriff Deputy Partner", PedHash.Sheriff01SMY, 0x5EF9FEC4);
        AddPartnerBtn("Spawn SWAT Tactical Partner (Rifle)", PedHash.Swat01SMY, 0x83BF0278);
        AddPartnerBtn("Spawn K9 Police Dog Partner", PedHash.Rottweiler, 0xA2719263);
        var dismissItem = new NativeItem("Dismiss Current Partner", "Removes your active AI partner.");
        dismissItem.Activated += (s, e) =>
        {
            if (partnerPed != null && partnerPed.Exists()) partnerPed.Delete();
            partnerPed = null;
            Notification.PostTicker("~y~[Partner]~s~ Patrol partner dismissed.", true);
        };
        partnerMenu.Add(dismissItem);
    }
    private void AddLockerAction(string title, string desc, Action act)
    {
        var item = new NativeItem(title, desc);
        item.Activated += (s, e) => act();
        lockerMenu.Add(item);
    }

    private void AddArmoryItem(string title, uint wepHash, int ammo)
    {
        var item = new NativeItem(title, "Equip from MRPD Armory.");
        item.Activated += (s, e) =>
        {
            Ped me = Game.Player.Character;
            me.Armor = 100;
            if (wepHash == 0)
            {
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x678B81B1, 1, false, false);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x8BB05FD7, 1, false, false);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x3656C8C1, 100, false, false);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x5EF9FEC4, 150, false, false);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x1D073A89, 60, false, false);
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x83BF0278, 240, false, false);
            }
            else
            {
                Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, wepHash, ammo, false, true);
                if (wepHash == 0x678B81B1)
                    Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x8BB05FD7, 1, false, false);
            }
            Notification.PostTicker("~y~[Armory]~s~ " + title + " equipped.", true);
        };
        armoryMenu.Add(item);
    }

    private void AddGarageCar(string title, VehicleHash hash)
    {
        var item = new NativeItem(title, "Deploy vehicle at MRPD Garage or curbside.");
        item.Activated += (s, e) =>
        {
            if (deptCar != null && deptCar.Exists()) deptCar.Delete();
            Ped me = Game.Player.Character;
            Vector3 pos = (me.Position.DistanceTo(mrpdCenter) < 55f) ? garageSpot : me.GetOffsetPosition(new Vector3(0f, 5.5f, 0f));
            deptCar = World.CreateVehicle(new Model(hash), pos, me.Heading);
            if (deptCar != null && deptCar.Exists())
            {
                deptCar.PlaceOnGround();
                deptCar.IsPersistent = true;
                me.SetIntoVehicle(deptCar, VehicleSeat.Driver);
                if (partnerPed != null && partnerPed.Exists())
                    partnerPed.SetIntoVehicle(deptCar, VehicleSeat.Passenger);
                Notification.PostTicker("~g~[Garage]~s~ " + title + " deployed.", true);
            }
        };
        garageMenu.Add(item);
    }

    private void AddPartnerBtn(string title, PedHash hash, uint wep)
    {
        var item = new NativeItem(title, "Spawns an AI partner who rides with you and backs you up.");
        item.Activated += (s, e) =>
        {
            if (partnerPed != null && partnerPed.Exists()) partnerPed.Delete();
            Ped me = Game.Player.Character;
            partnerPed = World.CreatePed(new Model(hash), me.GetOffsetPosition(new Vector3(1.5f, 1.5f, 0f)), me.Heading);
            if (partnerPed != null && partnerPed.Exists())
            {
                partnerPed.IsPersistent = true;
                partnerPed.Armor = 100;
                Function.Call(Hash.SET_PED_AS_COP, partnerPed.Handle, true);
                Function.Call(Hash.SET_PED_AS_GROUP_MEMBER, partnerPed.Handle, Function.Call< int >(Hash.GET_PED_GROUP_INDEX, me.Handle));
                Function.Call(Hash.SET_PED_NEVER_LEAVES_GROUP, partnerPed.Handle, true);
                if (wep != 0xA2719263)
                    Function.Call(Hash.GIVE_WEAPON_TO_PED, partnerPed.Handle, wep, 240, false, true);
                if (me.IsInVehicle())
                    partnerPed.SetIntoVehicle(me.CurrentVehicle, VehicleSeat.Passenger);
                Notification.PostTicker("~b~[Partner]~s~ " + title + " reporting for duty!", true);
            }
        };
        partnerMenu.Add(item);
    }

    private void ApplyCustomOutfit()
    {
        Ped me = Game.Player.Character;
        int h = me.Handle;
        bool isFemale = (me.Model.Hash == unchecked((int)0x9C9EFFD8));

        int[] tops = { 55, 53, 13, 26, 50, 220 };
        int[] topTex = { 0, 0, 0, 1, 0, 0 };
        int[] pants = { 35, 35, 25, 25, 33, 87 };
        int[] shoes = { 25, 25, 24, 24, 25, 25 };
        int[] vests = { 0, 10, 11, 12, 16 };
        int[] belts = { 58, 122, 129, 130, 15 };
        int[] hats = { -1, 46, 13, 10, 39 };

        Function.Call(Hash.SET_PED_HEAD_BLEND_DATA, h, faceIdx, faceIdx, 0, faceIdx, faceIdx, 0, 0.5f, 0.5f, 0f, false);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 2, hairIdx, 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 3, isFemale ? 14 : 0, 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 4, pants[shirtIdx], shirtIdx == 2 ? 1 : 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 6, shoes[shirtIdx], 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 8, belts[beltIdx], 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 9, vests[vestIdx], vestIdx == 2 ? 1 : 0, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 10, rankIdx > 0 ? 8 : 0, rankIdx, 0);
        Function.Call(Hash.SET_PED_COMPONENT_VARIATION, h, 11, tops[shirtIdx], topTex[shirtIdx], 0);

        if (hats[hatIdx] == -1) Function.Call(Hash.CLEAR_PED_PROP, h, 0);
        else Function.Call(Hash.SET_PED_PROP_INDEX, h, 0, hats[hatIdx], shirtIdx == 2 ? 1 : 0, true);

        Notification.PostTicker("~b~[Locker Room]~s~ Uniform updated (Style " + (shirtIdx + 1) + " | Vest " + vestIdx + " | Belt " + (beltIdx + 1) + " | Rank " + rankIdx + ").", true);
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

    private void MaintainStation()
    {
        Ped me = Game.Player.Character;
        Function.Call(Hash.REQUEST_IPL, "v_int_40");
        foreach (int dh in copDoors)
            Function.Call(Hash.SET_STATE_OF_CLOSEST_DOOR_OF_TYPE, dh, me.Position.X, me.Position.Y, me.Position.Z, false, 0f, false);

        if (me.Position.DistanceTo(mrpdCenter) > 55f) return;

        if (!stationPopulated || supPed == null || !supPed.Exists())
        {
            stationPopulated = true;
            supPed = World.CreatePed(new Model(PedHash.Cop01SMY), supSpot + new Vector3(0.8f, 0.6f, 0f), 180f);
            if (supPed != null && supPed.Exists())
            {
                supPed.IsPersistent = true;
                supPed.BlockPermanentEvents = true;
                supPed.Task.StartScenario("WORLD_HUMAN_CLIPBOARD", 0f);
            }
            armoryPed = World.CreatePed(new Model(PedHash.Cop01SFY), armorySpot + new Vector3(0.9f, 0f, 0f), 90f);
            if (armoryPed != null && armoryPed.Exists())
            {
                armoryPed.IsPersistent = true;
                armoryPed.BlockPermanentEvents = true;
                armoryPed.Task.StartScenario("WORLD_HUMAN_GUARD_STAND", 0f);
            }
        }

        World.DrawMarker(MarkerType.VerticalCylinder, supSpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.1f, 1.1f, 0.8f), Color.FromArgb(160, 30, 144, 255));
        World.DrawMarker(MarkerType.VerticalCylinder, armorySpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.1f, 1.1f, 0.8f), Color.FromArgb(160, 255, 165, 0));
        World.DrawMarker(MarkerType.VerticalCylinder, lockerSpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.1f, 1.1f, 0.8f), Color.FromArgb(160, 180, 90, 255));
        World.DrawMarker(MarkerType.VerticalCylinder, garageSpot - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.8f, 1.8f, 0.8f), Color.FromArgb(160, 50, 205, 50));

        if (me.Position.DistanceTo(supSpot) < 1.6f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) for ~b~Watch Supervisor~s~ (Debrief, Partner & Armor).");
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51))
            {
                me.Health = me.MaxHealth;
                me.Armor = 100;
                stationMenu.Visible = true;
                Notification.PostTicker("~b~[Supervisor]~s~ \"Shift log updated, armor restocked. Use the station menu for Partner, Locker & Garage.\"", true);
            }
        }
        else if (me.Position.DistanceTo(lockerSpot) < 1.6f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to open ~p~Locker Room & Uniform Customizer~s~.");
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) lockerMenu.Visible = true;
        }
        else if (me.Position.DistanceTo(armorySpot) < 1.6f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to open ~y~MRPD Armory~s~.");
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) armoryMenu.Visible = true;
        }
        else if (me.Position.DistanceTo(garageSpot) < 2.2f)
        {
            GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to open ~g~Police Fleet Garage~s~.");
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) garageMenu.Visible = true;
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
            Notification.PostTicker("~b~[MRPD Station + Realistic AI]~s~ Active! Press ~y~F9~s~ or visit MRPD Locker/Armory/Garage.", true);
        }

        bool f9Down = (GetAsyncKeyState(0x78) & 0x8000) != 0;
        if (f9Down && !f9WasDown) stationMenu.Visible = !stationMenu.Visible;
        f9WasDown = f9Down;

        if (pool.AreAnyVisible)
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 80, true);

        MaintainStation();

        if (Math.Sign(nextScan - Game.GameTime) == 1) return;
        nextScan = Game.GameTime + 450;

        Vehicle myCar = me.IsInVehicle() ? me.CurrentVehicle : me.LastVehicle;
        bool lightsOn = myCar != null && myCar.Exists() && myCar.IsSirenActive;
        bool gunThreat = false;
        Vector3 threatPos = me.Position;

        Ped[] peds = World.GetNearbyPeds(me, 75f);
        foreach (Ped p in peds)
        {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue;
            if (p == supPed || p == armoryPed || p == partnerPed) continue;
            int pType = Function.Call< int >(Hash.GET_PED_TYPE, p.Handle);
            uint wep = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, p.Handle);
            if (pType != 6 && IsGun(wep) && (p.IsInCombat || p.IsShooting))
            {
                gunThreat = true;
                threatPos = p.Position;
            }
        }

        if (lightsOn)
        {
            foreach (Vehicle v in World.GetNearbyVehicles(me, 22f))
            {
                if (v == null || !v.Exists() || v == myCar) continue;
                Ped drv = v.Driver;
                if (drv == null || !drv.Exists() || drv.IsPlayer) continue;
                if (Function.Call< int >(Hash.GET_PED_TYPE, drv.Handle) == 6) continue;
                if (v.Position.DistanceTo(me.Position) > 5f)
                    Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, drv.Handle, v.Handle, 27, 1100);
            }
        }

        foreach (Ped p in peds)
        {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue;
            if (p == supPed || p == armoryPed || p == partnerPed) continue;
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
                        Function.Call(Hash.SET_PED_SUFFERS_CRITICAL_HITS, h, false);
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
                {
                    Function.Call(Hash.GIVE_WEAPON_TO_PED, h, 0x5EF9FEC4, 120, false, true);
                }
                continue;
            }

            if (st == 2) continue;

            bool stunned = Function.Call< bool >(Hash.IS_PED_BEING_STUNNED, h, 0);
            bool aimedAt = !p.IsInVehicle() && me.IsAiming && Function.Call< bool >(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player.Handle, h) && p.Position.DistanceTo(me.Position) < 14f;

            if (!p.IsInVehicle() && !IsGun(w) && (stunned || (aimedAt && !gunThreat)))
            {
                aiState[h] = 2;
                p.IsPersistent = true;
                p.BlockPermanentEvents = true;
                p.Task.ClearAll();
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
                if (st != 1)
                {
                    aiState[h] = 1;
                    p.BlockPermanentEvents = true;
                    p.Task.ClearAll();
                    Function.Call(Hash.TASK_COWER, h, -1);
                }
            }
            else if (st == 1)
            {
                aiState[h] = 0;
                p.BlockPermanentEvents = false;
                p.Task.ClearAll();
                Function.Call(Hash.TASK_WANDER_STANDARD, h, 10f, 10);
            }
            else
            {
                Function.Call(Hash.SET_PED_FLEE_ATTRIBUTES, h, 0, false);
            }
        }
    }
}
