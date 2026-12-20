using System;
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
    private NativeMenu mainMenu = new NativeMenu("LSPD CAD", "DEPARTMENT & PATROL");
    private NativeMenu deptMenu = new NativeMenu("DEPARTMENTS", "SELECT AGENCY");
    private NativeMenu carMenu = new NativeMenu("GARAGE", "SPAWN PATROL UNIT");
    private NativeMenu pedMenu = new NativeMenu("STOP THE PED", "SUSPECT INTERACTION");
    private NativeMenu askMenu = new NativeMenu("QUESTION SUSPECT", "FIELD INTERVIEW");

    private bool onDuty = false, holstered = true, torchOn = false, isCuffed = false, f10WasDown = false, sirenAudible = false;
    private string agency = "LSPD", callsign = "1-ADAM-12", status = "10-7 OFF DUTY";
    private int shiftXP = 0, tapTimer = 0, tapCount = 0, hornHoldUntil = 0;
    private bool hornTriggered = false;
    private uint dutyPistol = 0x5EF9FEC4;
    private Vehicle cruiser = null, pulledCar = null;
    private Blip stopBlip = null;
    private Ped targetPed = null;
    private Random rng = new Random();

    private readonly Vector3 mrpdDesk = new Vector3(441.2f, -981.9f, 30.7f);
    private readonly Vector3 mrpdArmory = new Vector3(452.3f, -980.1f, 30.7f);
    private readonly Vector3 mrpdGarage = new Vector3(446.8f, -1018.5f, 28.6f);
    private readonly int[] allStationDoors = {
        631614199, -1320876379, 185711165, -2023754432,
        -1033001619, 1557126584, -1437850419, 749848321,
        -1156020871, 1145337974, -844496820
    };
    public LSPatrolEnhancement()
    {
        SetupMenus();
        Tick += OnTick;
    }

    private void RadioDispatch(string title, string msg)
    {
        Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Menu_Accept", "Phone_SoundSet_Default", true);
        Notification.PostTicker("~b~[" + title + "]~s~ " + msg, true);
    }

    private void PedSpeak(Ped p, string speech, string subtitle)
    {
        if (p == null || !p.Exists()) return;
        Function.Call(Hash.PLAY_PED_AMBIENT_SPEECH_NATIVE, p.Handle, speech, "SPEECH_PARAMS_FORCE_NORMAL");
        Notification.PostTicker("~y~[Suspect]~s~ \"" + subtitle + "\"", true);
    }

    private void SetupMenus()
    {
        pool.Add(mainMenu);
        pool.Add(deptMenu);
        pool.Add(carMenu);
        pool.Add(pedMenu);
        pool.Add(askMenu);

        var itemDuty = new NativeItem("Clock In / Clock Out (10-41 / 10-7)", "Toggle active patrol duty and load duty belt.");
        itemDuty.Activated += (s, e) => ToggleDuty();
        mainMenu.Add(itemDuty);

        var itemStop = new NativeItem("Initiate / Release Traffic Stop", "Or hold Horn for 0.6s behind a car in your lane.");
        itemStop.Activated += (s, e) => HandleTrafficStop();
        mainMenu.Add(itemStop);

        var itemLights = new NativeItem("Toggle Emergency Lights (ON / OFF)", "Turn cruiser lightbar on or off cleanly.");
        itemLights.Activated += (s, e) => ToggleEmergencyLights();
        mainMenu.Add(itemLights);

        var itemSiren = new NativeItem("Toggle Siren Sound (Code 2 / Code 3)", "Switch between silent lights and full siren wail.");
        itemSiren.Activated += (s, e) => ToggleSirenAudio();
        mainMenu.Add(itemSiren);

        mainMenu.AddSubMenu(pedMenu);
        mainMenu.AddSubMenu(deptMenu);
        mainMenu.AddSubMenu(carMenu);

        var itemWarp = new NativeItem("Warp to Mission Row Station Desk", "Teleport inside unlocked MRPD lobby & offices.");
        itemWarp.Activated += (s, e) => { Game.Player.Character.Position = mrpdDesk; };
        mainMenu.Add(itemWarp);

        var itemId = new NativeItem("Ask for ID & Run CAD Warrant Check", "Check driver/pedestrian license and warrant status.");
        itemId.Activated += (s, e) => RunIdCheck();
        pedMenu.Add(itemId);

        pedMenu.AddSubMenu(askMenu);

        var itemExit = new NativeItem("Order Driver Out of Vehicle", "Command stopped driver to step out onto sidewalk.");
        itemExit.Activated += (s, e) =>
        {
            if (pulledCar != null && pulledCar.Exists() && pulledCar.Driver != null && pulledCar.Driver.Exists())
            {
                targetPed = pulledCar.Driver;
                targetPed.Task.LeaveVehicle();
                targetPed.BlockPermanentEvents = true;
                PedSpeak(targetPed, "APOLOGY_NO_TROUBLE", "Alright officer, I'm stepping out right now.");
            }
        };
        pedMenu.Add(itemExit);

        var itemPat = new NativeItem("Pat Down / Search Suspect", "Search pockets for weapons or illegal narcotics.");
        itemPat.Activated += (s, e) => PatDownSuspect();
        pedMenu.Add(itemPat);

        var itemCuff = new NativeItem("Handcuff / Uncuff Suspect", "Place suspect in restraints behind their back.");
        itemCuff.Activated += (s, e) => ToggleCuffs();
        pedMenu.Add(itemCuff);

        var itemSeat = new NativeItem("Place Suspect in Rear Cruiser Seat", "Escort cuffed suspect into back seat of your cruiser.");
        itemSeat.Activated += (s, e) =>
        {
            if (targetPed != null && targetPed.Exists() && cruiser != null && cruiser.Exists())
            {
                targetPed.SetIntoVehicle(cruiser, VehicleSeat.RightRear);
                shiftXP += 15;
                RadioDispatch("CAD", "Suspect secured in rear of " + callsign + " (+15 XP).");
            }
        };
        pedMenu.Add(itemSeat);

        AddQuestion("Ask: Where are you heading?", "DEST");
        AddQuestion("Ask: Why were you driving/acting like that?", "BEHAVIOR");
        AddQuestion("Ask: Have you had anything to drink or smoke?", "SUBSTANCE");
        AddQuestion("Ask: Anything illegal on you or in the car?", "SEARCH");

        AddDept("LSPD (City Police)", "LSPD", "1-ADAM-12", PedHash.Cop01SMY);
        AddDept("LSSD (Blaine County Sheriff)", "LSSD", "2-DAVID-20", PedHash.Sheriff01SMY);
        AddDept("SAHP (Highway Patrol)", "SAHP", "3-HENRY-08", PedHash.Hwaycop01SMY);
        AddDept("NOOSE / SWAT Tactical", "SWAT", "4-KING-01", PedHash.Swat01SMY);

        AddCruiser("LSPD Patrol Cruiser", VehicleHash.Police);
        AddCruiser("LSPD Buffalo Interceptor", VehicleHash.Police2);
        AddCruiser("LSPD Torrence Interceptor", VehicleHash.Police3);
        AddCruiser("Unmarked Detective Cruiser", VehicleHash.Police4);
        AddCruiser("Sheriff Cruiser", VehicleHash.Sheriff);
        AddCruiser("Sheriff SUV", VehicleHash.Sheriff2);
        AddCruiser("SAHP Police Bike", VehicleHash.Policeb);
        AddCruiser("SWAT Riot BearCat", VehicleHash.Riot);
    }

    private void ToggleEmergencyLights()
    {
        Ped me = Game.Player.Character;
        Vehicle v = me.IsInVehicle() ? me.CurrentVehicle : cruiser;
        if (v == null || !v.Exists()) return;
        v.IsSirenActive = !v.IsSirenActive;
        if (v.IsSirenActive) Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, v.Handle, !sirenAudible);
        Notification.PostTicker(v.IsSirenActive ? "~b~[Lightbar]~s~ Emergency Lights ~g~ON~s~" : "~b~[Lightbar]~s~ Emergency Lights ~r~OFF~s~", true);
    }

    private void ToggleSirenAudio()
    {
        Ped me = Game.Player.Character;
        Vehicle v = me.IsInVehicle() ? me.CurrentVehicle : cruiser;
        if (v == null || !v.Exists()) return;
        sirenAudible = !sirenAudible;
        if (sirenAudible) v.IsSirenActive = true;
        Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, v.Handle, !sirenAudible);
        Notification.PostTicker(sirenAudible ? "~b~[Siren]~s~ Code 3: ~r~Siren Wail ON~s~" : "~b~[Siren]~s~ Code 2: ~y~Silent Lights Only~s~", true);
    }
    private void AddQuestion(string label, string topic)
    {
        var item = new NativeItem(label, "Dynamic scenario-based interview with ped voice.");
        item.Activated += (s, e) =>
        {
            Ped p = GetClosestSubject();
            if (p == null) return;
            targetPed = p;
            int roll = rng.Next(3);
            if (topic == "DEST")
                PedSpeak(p, roll == 0 ? "GENERIC_HI" : "APOLOGY_NO_TROUBLE",
                    roll == 0 ? "Just heading home from work over in Vinewood, officer." :
                    roll == 1 ? "Picking up my cousin from Pillbox Hill, I didn't realize I was speeding." :
                                "Look, I'm late for my shift at the docks, can we make this quick?");
            else if (topic == "BEHAVIOR")
                PedSpeak(p, roll == 2 ? "GENERIC_CURSE_MED" : "APOLOGY_NO_TROUBLE",
                    roll == 0 ? "My bad officer, my phone fell under the seat and I swerved." :
                    roll == 1 ? "Sorry about that, the brakes on this thing are acting up." :
                                "Man, everybody drives crazy in Los Santos, why single me out?");
            else if (topic == "SUBSTANCE")
                PedSpeak(p, roll == 0 ? "APOLOGY_NO_TROUBLE" : "GENERIC_CURSE_MED",
                    roll == 0 ? "Not a drop today, officer—I'm completely sober." :
                    roll == 1 ? "Okay look... I had one beer with dinner two hours ago." :
                                "I don't touch that stuff, you can check my eyes!");
            else
                PedSpeak(p, roll == 2 ? "GENERIC_CURSE_MED" : "GENERIC_THANKS",
                    roll == 0 ? "Nothing illegal at all, you can look if you want." :
                    roll == 1 ? "Just my tools and groceries in the trunk, nothing crazy." :
                                "I know my rights, officer—I don't consent to anything!");
        };
        askMenu.Add(item);
    }

    private Ped GetClosestSubject()
    {
        Ped me = Game.Player.Character;
        if (targetPed != null && targetPed.Exists() && targetPed.Position.DistanceTo(me.Position) < 8f) return targetPed;
        Ped best = null;
        float bestDist = 7f;
        foreach (Ped p in World.GetNearbyPeds(me, 7f))
        {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue;
            if (Function.Call< int >(Hash.GET_PED_TYPE, p.Handle) == 6) continue;
            float d = p.Position.DistanceTo(me.Position);
            if (d < bestDist) { bestDist = d; best = p; }
        }
        return best;
    }

    private void RunIdCheck()
    {
        Ped p = GetClosestSubject();
        if (p == null) { Notification.PostTicker("~r~No suspect nearby.~s~", true); return; }
        targetPed = p;
        p.BlockPermanentEvents = true;
        PedSpeak(p, "GENERIC_THANKS", "Here's my ID card, officer.");
        int r = rng.Next(4);
        string plate = (pulledCar != null && pulledCar.Exists()) ? pulledCar.Mods.LicensePlate : "N/A";
        string rec = (r == 0) ? "~g~VALID LICENSE | NO WARRANTS~s~" :
                     (r == 1) ? "~y~SUSPENDED LICENSE | CITATION ELIGIBLE~s~" :
                     (r == 2) ? "~r~ACTIVE ARREST WARRANT (211 BURGLARY)~s~" :
                                "~r~ACTIVE WARRANT (NARCOTICS POSSESSION)~s~";
        RadioDispatch("CAD RECORDS", "Plate [" + plate + "] -> " + rec);
        shiftXP += 5;
    }

    private void PatDownSuspect()
    {
        Ped p = GetClosestSubject();
        if (p == null) return;
        targetPed = p;
        Function.Call(Hash.REQUEST_ANIM_DICT, "anim@gangops@facility@servers@bodysearch@");
        Game.Player.Character.Task.PlayAnimation("anim@gangops@facility@servers@bodysearch@", "player_search", 8f, 1800, AnimationFlags.UpperBodyOnly);
        int r = rng.Next(3);
        string found = (r == 0) ? "~g~Clean (Wallet, Keys, Phone)~s~" :
                       (r == 1) ? "~r~Contraband: Baggy of Methamphetamine~s~" :
                                  "~r~Concealed Switchblade & Unmarked Pills~s~";
        Notification.PostTicker("~b~[Pat-Down Result]~s~ " + found, true);
        if (r > 0) PedSpeak(p, "GENERIC_CURSE_MED", "That's not mine! Somebody planted that on me!");
    }

    private void ToggleCuffs()
    {
        Ped p = GetClosestSubject();
        if (p == null) return;
        targetPed = p;
        isCuffed = !isCuffed;
        Function.Call(Hash.SET_ENABLE_HANDCUFFS, p.Handle, isCuffed);
        if (isCuffed)
        {
            p.BlockPermanentEvents = true;
            Function.Call(Hash.REQUEST_ANIM_DICT, "mp_arresting");
            p.Task.PlayAnimation("mp_arresting", "idle", 8f, -1, AnimationFlags.Loop | AnimationFlags.UpperBodyOnly);
            PedSpeak(p, "GENERIC_CURSE_MED", "Watch the wrists! Alright, I'm not resisting!");
            shiftXP += 10;
        }
        else { p.Task.ClearAll(); p.BlockPermanentEvents = false; }
    }

    private void HandleTrafficStop()
    {
        Ped me = Game.Player.Character;
        if (stopBlip != null && stopBlip.Exists()) { stopBlip.Delete(); stopBlip = null; }
        if (pulledCar != null && pulledCar.Exists())
        {
            if (pulledCar.Driver != null && pulledCar.Driver.Exists())
            {
                pulledCar.Driver.BlockPermanentEvents = false;
                pulledCar.Driver.Task.CruiseWithVehicle(pulledCar, 15f, DrivingStyle.Normal);
            }
            pulledCar = null;
            status = "10-8 ON PATROL";
            RadioDispatch("DISPATCH", callsign + " clear from traffic stop, back 10-8.");
            return;
        }
        Vector3 ahead = me.GetOffsetPosition(new Vector3(0f, 16f, 0f));
        Vehicle best = null;
        float bestDist = 24f;
        foreach (Vehicle v in World.GetNearbyVehicles(ahead, 24f))
        {
            if (v == null || !v.Exists() || v == cruiser || v.Driver == null || !v.Driver.Exists() || v.IsDead) continue;
            float hDiff = Math.Abs(v.Heading - me.Heading);
            if (hDiff > 65f && hDiff < 295f) continue;
            float d = v.Position.DistanceTo(ahead);
            if (d < bestDist) { bestDist = d; best = v; }
        }
        if (best != null)
        {
            pulledCar = best;
            targetPed = best.Driver;
            status = "10-11 TRAFFIC STOP";
            stopBlip = best.AddBlip();
            stopBlip.Color = BlipColor.Yellow;
            if (me.IsInVehicle())
            {
                me.CurrentVehicle.IsSirenActive = true;
                sirenAudible = false;
                Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, me.CurrentVehicle.Handle, true);
            }
            best.Driver.BlockPermanentEvents = true;
            Vector3 curb = best.GetOffsetPosition(new Vector3(3.8f, 16f, 0f));
            Function.Call(Hash.TASK_VEHICLE_PARK, best.Driver.Handle, best.Handle, curb.X, curb.Y, curb.Z, best.Heading, 0, 12f, true);
            RadioDispatch("10-11 STOP", "Pulling over [" + best.Mods.LicensePlate + "] — follow yellow blip to curb.");
        }
        else Notification.PostTicker("~y~No vehicle ahead in your lane to pull over.~s~", true);
    }
        private void AddDept(string label, string code, string unit, PedHash model)
    {
        var item = new NativeItem(label, "Switch agency, uniform, and CAD callsign.");
        item.Activated += (s, e) =>
        {
            agency = code; callsign = unit;
            Game.Player.ChangeModel(new Model(model));
            if (onDuty) EquipGear();
            RadioDispatch("CAD UPDATE", "Unit " + callsign + " assigned to " + agency + ".");
        };
        deptMenu.Add(item);
    }

    private void AddCruiser(string label, VehicleHash hash)
    {
        var item = new NativeItem(label, "Spawn patrol vehicle in MRPD garage or curbside.");
        item.Activated += (s, e) =>
        {
            if (cruiser != null && cruiser.Exists()) cruiser.Delete();
            Ped me = Game.Player.Character;
            Vector3 pos = (me.Position.DistanceTo(mrpdDesk) < 40f) ? mrpdGarage : me.GetOffsetPosition(new Vector3(0f, 5.5f, 0f));
            cruiser = World.CreateVehicle(new Model(hash), pos, me.Heading);
            if (cruiser != null && cruiser.Exists())
            {
                cruiser.PlaceOnGround(); cruiser.IsPersistent = true;
                me.SetIntoVehicle(cruiser, VehicleSeat.Driver);
                RadioDispatch("GARAGE", label + " deployed for " + callsign + ".");
            }
        };
        carMenu.Add(item);
    }

    private void EquipGear()
    {
        Ped me = Game.Player.Character;
        me.Armor = 100;
        Function.Call(Hash.SET_PED_AS_COP, me.Handle, true);
        Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, me.Handle, true);
        Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x678B81B1, 1, false, false);
        Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x8BB05FD7, 1, false, false);
        Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x3656C8C1, 100, false, false);
        Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, dutyPistol, 120, false, false);
        if (agency == "SWAT") Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x83BF0278, 240, false, true);
        Function.Call(Hash.SET_CURRENT_PED_WEAPON, me.Handle, 0xA2719263, true);
        holstered = true;
    }

    private void ToggleDuty()
    {
        onDuty = !onDuty;
        if (onDuty)
        {
            status = "10-8 ON PATROL"; Game.MaxWantedLevel = 0; Game.Player.WantedLevel = 0;
            EquipGear();
            RadioDispatch("DISPATCH", callsign + " showing 10-41 and 10-8. Have a safe shift.");
        }
        else
        {
            status = "10-7 OFF DUTY"; Game.MaxWantedLevel = 5;
            Function.Call(Hash.SET_PED_AS_COP, Game.Player.Character.Handle, false);
            Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, Game.Player.Character.Handle, true);
            RadioDispatch("DISPATCH", callsign + " showing 10-42 off duty.");
        }
    }

    private void OnTick(object sender, EventArgs e)
    {
        pool.Process();
        Ped me = Game.Player.Character;
        if (me == null || !me.Exists()) return;

        bool f10Down = (GetAsyncKeyState(0x79) & 0x8000) != 0;
        if ((f10Down && !f10WasDown) || Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 171))
            mainMenu.Visible = !mainMenu.Visible;
        f10WasDown = f10Down;

        Function.Call(Hash.REQUEST_IPL, "v_int_40");
        foreach (int dh in allStationDoors)
            Function.Call(Hash.SET_STATE_OF_CLOSEST_DOOR_OF_TYPE, dh, me.Position.X, me.Position.Y, me.Position.Z, false, 0f, false);

        if (pulledCar != null && pulledCar.Exists() && pulledCar.Driver != null && pulledCar.Driver.Exists() && !pulledCar.Driver.IsDead)
        {
            pulledCar.Driver.BlockPermanentEvents = true;
            if (pulledCar.Driver.IsInVehicle(pulledCar))
            {
                if (pulledCar.Speed < 3.5f)
                    Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, pulledCar.Driver.Handle, pulledCar.Handle, 27, 500);
            }
        }

        if (onDuty)
        {
            Game.Player.WantedLevel = 0;
            Function.Call(Hash.SET_PED_AS_COP, me.Handle, true);
            var cad = new TextElement("~b~[" + agency + " | " + callsign + "]~s~ " + status + " | ~g~XP: " + shiftXP,
                new PointF(GTA.UI.Screen.Width / 2f, 12f), 0.34f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Center);
            cad.Outline = true;
            cad.Draw();
        }

        if (me.IsInVehicle() && onDuty)
        {
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 29, true);
            if (Function.Call< bool >(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, 29)) ToggleEmergencyLights();
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 85) || Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 47)) ToggleSirenAudio();
            if (Function.Call< bool >(Hash.IS_CONTROL_PRESSED, 0, 86))
            {
                if (!hornTriggered)
                {
                    if (hornHoldUntil == 0) hornHoldUntil = Game.GameTime + 650;
                    else if (Math.Sign(Game.GameTime - hornHoldUntil) == 1)
                    {
                        hornTriggered = true;
                        HandleTrafficStop();
                    }
                }
            }
            else { hornHoldUntil = 0; hornTriggered = false; }
        }

        if (me.Position.DistanceTo(mrpdDesk) < 25f)
        {
            World.DrawMarker(MarkerType.VerticalCylinder, mrpdDesk - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.2f, 1.2f, 0.8f), Color.FromArgb(150, 30, 144, 255));
            World.DrawMarker(MarkerType.VerticalCylinder, mrpdArmory - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.2f, 1.2f, 0.8f), Color.FromArgb(150, 255, 165, 0));
            if (me.Position.DistanceTo(mrpdDesk) < 1.6f)
            {
                GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to Clock In/Out.");
                if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) ToggleDuty();
            }
            if (me.Position.DistanceTo(mrpdArmory) < 1.6f && onDuty)
            {
                GTA.UI.Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to restock ~y~Armory Gear & Rifle~s~.");
                if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51))
                {
                    EquipGear();
                    Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x83BF0278, 240, false, false);
                    RadioDispatch("ARMORY", "Duty belt, armor, and Carbine Rifle signed out.");
                }
            }
        }

        if (!me.IsInVehicle() && onDuty)
        {
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 36))
            {
                tapCount = (Math.Sign(tapTimer - Game.GameTime) == 1) ? tapCount + 1 : 1;
                tapTimer = Game.GameTime + 420;
                if (tapCount == 2)
                {
                    tapCount = 0;
                    Function.Call(Hash.REQUEST_ANIM_DICT, "reaction@intimidation@cop@unarmed");
                    me.Task.PlayAnimation("reaction@intimidation@cop@unarmed", "intro", 8f, 650, AnimationFlags.UpperBodyOnly);
                    uint cur = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, me.Handle);
                    holstered = (cur != 0xA2719263);
                    Function.Call(Hash.SET_CURRENT_PED_WEAPON, me.Handle, holstered ? 0xA2719263 : dutyPistol, true);
                }
            }
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 47))
            {
                torchOn = !torchOn;
                uint w = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, me.Handle);
                if (w == 0xA2719263) Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x8BB05FD7, 1, false, true);
                else Function.Call(Hash.GIVE_WEAPON_COMPONENT_TO_PED, me.Handle, w, 0x359B7AAE);
            }
            if (torchOn) Function.Call((Hash)0x988DB6FE9B3AC000, me.Handle, true);
        }
    }
}

