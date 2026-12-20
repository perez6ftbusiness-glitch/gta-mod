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
    private NativeMenu mainMenu = new NativeMenu("BLUELINE CAD", "DISPATCH & PATROL");
    private NativeMenu deptMenu = new NativeMenu("DEPARTMENTS", "SELECT AGENCY");
    private NativeMenu carMenu = new NativeMenu("GARAGE", "SPAWN PATROL UNIT");
    private NativeMenu pedMenu = new NativeMenu("STOP THE PED", "SUSPECT INTERACTION");
    private NativeMenu askMenu = new NativeMenu("FIELD INTERVIEW", "DYNAMIC AI QUESTIONING");

    private bool onDuty = false, holstered = true, torchOn = false, isCuffed = false, f10WasDown = false, sirenAudible = false, orderExit = false;
    private string agency = "LSPD", callsign = "SAM-44", status = "Out Of Service", cadHeader = "OFFICER STATUS", cadLine = "10-7 Out Of Service";
    private int shiftXP = 0, tapTimer = 0, tapCount = 0, hornHoldUntil = 0, qIndex = 0;
    private bool hornTriggered = false;
    private uint dutyPistol = 0x5EF9FEC4;
    private Vehicle cruiser = null, pulledCar = null;
    private Blip stopBlip = null;
    private Ped targetPed = null;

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

    private int NextRoll(int max)
    {
        qIndex++;
        return Math.Abs((Guid.NewGuid().GetHashCode() + qIndex) % max);
    }

    private void RadioDispatch(string header, string msg, bool alertTone)
    {
        Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, alertTone ? "Beep_Red" : "Beep_Green", "DLC_HEIST_HACKING_SNAKE_SOUNDS", true);
        cadHeader = header.ToUpper();
        cadLine = msg;
    }

    private void PedSpeak(Ped p, string speech, string subtitle)
    {
        if (p == null || !p.Exists()) return;
        Function.Call(Hash.PLAY_PED_AMBIENT_SPEECH_NATIVE, p.Handle, speech, "SPEECH_PARAMS_FORCE_NORMAL");
        Notification.PostTicker("~y~[Subject]~s~ \"" + subtitle + "\"", true);
    }

    private void SetupMenus()
    {
        pool.Add(mainMenu);
        pool.Add(deptMenu);
        pool.Add(carMenu);
        pool.Add(pedMenu);
        pool.Add(askMenu);

        var itemDuty = new NativeItem("Clock In / Out (10-41 / 10-42)", "Go In Service or Out Of Service with BlueLine Dispatch.");
        itemDuty.Activated += (s, e) => ToggleDuty();
        mainMenu.Add(itemDuty);

        var itemStop = new NativeItem("Initiate / Clear Traffic Stop (10-11)", "Or hold Horn for 0.6s behind a car in your lane.");
        itemStop.Activated += (s, e) => HandleTrafficStop();
        mainMenu.Add(itemStop);

        var itemLights = new NativeItem("Toggle Emergency Lights (ON / OFF)", "Turn cruiser lightbar on or off cleanly.");
        itemLights.Activated += (s, e) => ToggleEmergencyLights();
        mainMenu.Add(itemLights);

        var itemSiren = new NativeItem("Toggle Siren Wail (Code 2 / Code 3)", "Switch between silent lights and full siren wail.");
        itemSiren.Activated += (s, e) => ToggleSirenAudio();
        mainMenu.Add(itemSiren);

        mainMenu.AddSubMenu(pedMenu);
        mainMenu.AddSubMenu(deptMenu);
        mainMenu.AddSubMenu(carMenu);

        var itemWarp = new NativeItem("Warp to Mission Row Station Desk", "Teleport inside unlocked MRPD lobby & offices.");
        itemWarp.Activated += (s, e) => { Game.Player.Character.Position = mrpdDesk; };
        mainMenu.Add(itemWarp);

        var itemId = new NativeItem("Ask for ID & Run CAD Warrant Check", "Check license & warrants in BlueLine CAD.");
        itemId.Activated += (s, e) => RunIdCheck();
        pedMenu.Add(itemId);

        pedMenu.AddSubMenu(askMenu);

        var itemExit = new NativeItem("Order Driver Out of Vehicle", "Driver exits and stays standing on sidewalk.");
        itemExit.Activated += (s, e) => OrderDriverOut();
        pedMenu.Add(itemExit);

        var itemPat = new NativeItem("Pat Down / Search Suspect", "Search pockets for weapons or narcotics.");
        itemPat.Activated += (s, e) => PatDownSuspect();
        pedMenu.Add(itemPat);

        var itemCuff = new NativeItem("Handcuff / Uncuff Suspect", "Restrain suspect behind their back.");
        itemCuff.Activated += (s, e) => ToggleCuffs();
        pedMenu.Add(itemCuff);

        var itemSeat = new NativeItem("Place Suspect in Rear Cruiser Seat", "Secure cuffed suspect in back of your cruiser.");
        itemSeat.Activated += (s, e) =>
        {
            if (targetPed != null && targetPed.Exists() && cruiser != null && cruiser.Exists())
            {
                targetPed.SetIntoVehicle(cruiser, VehicleSeat.RightRear);
                shiftXP += 15;
                RadioDispatch("CAD TRANSPORT", "Suspect secured in rear of " + callsign + " (+15 XP)", false);
            }
        };
        pedMenu.Add(itemSeat);

        AddQuestion("Ask: Where are you coming from / heading?", "DEST");
        AddQuestion("Ask: Why were you driving/acting like that?", "BEHAVIOR");
        AddQuestion("Ask: Any alcohol, pills, or narcotics tonight?", "SUBSTANCE");
        AddQuestion("Ask: Anything illegal inside the vehicle?", "SEARCH");

        AddDept("LSPD (City Police)", "LSPD", "SAM-44", PedHash.Cop01SMY);
        AddDept("LSSD (Blaine County Sheriff)", "LSSD", "DAVID-20", PedHash.Sheriff01SMY);
        AddDept("SAHP (Highway Patrol)", "SAHP", "HENRY-08", PedHash.Hwaycop01SMY);
        AddDept("NOOSE / SWAT Tactical", "SWAT", "KING-01", PedHash.Swat01SMY);

        AddCruiser("LSPD Patrol Cruiser", VehicleHash.Police);
        AddCruiser("LSPD Buffalo Interceptor", VehicleHash.Police2);
        AddCruiser("LSPD Torrence Interceptor", VehicleHash.Police3);
        AddCruiser("Unmarked Detective Cruiser", VehicleHash.Police4);
        AddCruiser("Sheriff Cruiser", VehicleHash.Sheriff);
        AddCruiser("Sheriff SUV", VehicleHash.Sheriff2);
        AddCruiser("SAHP Police Bike", VehicleHash.Policeb);
        AddCruiser("SWAT Riot BearCat", VehicleHash.Riot);
    }
    private void OrderDriverOut()
    {
        if (pulledCar != null && pulledCar.Exists() && pulledCar.Driver != null && pulledCar.Driver.Exists())
        {
            orderExit = true;
            targetPed = pulledCar.Driver;
            pulledCar.IsEngineRunning = false;
            targetPed.BlockPermanentEvents = true;
            targetPed.Task.ClearAllImmediately();
            Function.Call(Hash.TASK_LEAVE_VEHICLE, targetPed.Handle, pulledCar.Handle, 0);
            PedSpeak(targetPed, "APOLOGY_NO_TROUBLE", "Alright officer, stepping out—hands where you can see them.");
        }
    }

    private void AddQuestion(string label, string topic)
    {
        var item = new NativeItem(label, "Guaranteed unique suspect response every time.");
        item.Activated += (s, e) =>
        {
            Ped p = GetClosestSubject();
            if (p == null) return;
            targetPed = p;
            int mood = NextRoll(6);
            if (topic == "DEST")
            {
                string[] lines = {
                    "Just got off a 12-hour shift at Pillbox, heading home to Mirror Park.",
                    "Picking up my little brother from the train station down on Strawberry.",
                    "Honestly officer, I'm lost—my GPS keeps rerouting me around Downtown.",
                    "Going to meet my probation officer... wait, forget I said that.",
                    "Why does it matter where I'm going? Am I being detained?",
                    "Just grabbing food at Burger Shot before heading back to Sandy Shores."
                };
                PedSpeak(p, mood >= 3 ? "GENERIC_CURSE_MED" : "GENERIC_HI", lines[mood]);
            }
            else if (topic == "BEHAVIOR")
            {
                string[] lines = {
                    "I dropped my coffee between the seats and reached down, totally my fault.",
                    "The alignment on this car is shot, it pulls hard to the left.",
                    "I didn't see the speed sign back there, I'll slow it right down.",
                    "Someone was tailgating me with high beams so I tried to get away!",
                    "Look man, I'm having a terrible night—just write the ticket.",
                    "I wasn't even going that fast, your radar must be broken!"
                };
                PedSpeak(p, mood >= 4 ? "GENERIC_CURSE_MED" : "APOLOGY_NO_TROUBLE", lines[mood]);
            }
            else if (topic == "SUBSTANCE")
            {
                string[] lines = {
                    "Zero alcohol, zero drugs—I'm the designated driver tonight.",
                    "Okay look... I had two beers watching the game an hour ago.",
                    "Only prescription allergy meds, nothing that impairs driving.",
                    "Man, I smell like weed because my passenger was smoking earlier!",
                    "I plead the fifth on that question, officer.",
                    "Check my eyes, test me—I'm 100% clean!"
                };
                PedSpeak(p, mood >= 3 ? "GENERIC_CURSE_MED" : "APOLOGY_NO_TROUBLE", lines[mood]);
            }
            else
            {
                string[] lines = {
                    "Nothing at all—just gym clothes and a spare tire in the back.",
                    "My cousin borrowed this car yesterday, I hope he didn't leave anything.",
                    "I have a pocket knife for opening boxes at work, nothing else.",
                    "You do NOT have permission to search my vehicle without a warrant!",
                    "Look, there's a few loose pills in the glovebox—they're just vitamins!",
                    "I'm completely clean, I have nothing to hide."
                };
                PedSpeak(p, mood >= 3 ? "GENERIC_CURSE_MED" : "GENERIC_THANKS", lines[mood]);
                if (mood == 4 && !p.IsInVehicle())
                {
                    p.BlockPermanentEvents = false;
                    p.Task.FleeFrom(Game.Player.Character);
                    RadioDispatch("10-99 FOOT PURSUIT", "Suspect fleeing on foot from traffic stop!", true);
                }
            }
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
        PedSpeak(p, "GENERIC_THANKS", "Here's my license and registration, officer.");
        int r = NextRoll(4);
        string plate = (pulledCar != null && pulledCar.Exists()) ? pulledCar.Mods.LicensePlate : "N/A";
        string rec = (r == 0) ? "~g~VALID LICENSE | NO WARRANTS~s~" :
                     (r == 1) ? "~y~SUSPENDED LICENSE | CITATION~s~" :
                     (r == 2) ? "~r~ACTIVE WARRANT (211 BURGLARY)~s~" :
                                "~r~ACTIVE WARRANT (NARCOTICS)~s~";
        RadioDispatch("CAD RECORDS [" + plate + "]", rec, r >= 2);
        shiftXP += 5;
    }

    private void PatDownSuspect()
    {
        Ped p = GetClosestSubject();
        if (p == null) return;
        targetPed = p;
        Function.Call(Hash.REQUEST_ANIM_DICT, "anim@gangops@facility@servers@bodysearch@");
        Game.Player.Character.Task.PlayAnimation("anim@gangops@facility@servers@bodysearch@", "player_search", 8f, 1800, AnimationFlags.UpperBodyOnly);
        int r = NextRoll(3);
        string found = (r == 0) ? "~g~Clean (Wallet, Keys, Phone)~s~" :
                       (r == 1) ? "~r~Contraband: Baggy of Amphetamines~s~" :
                                  "~r~Concealed Switchblade & Blue Pills~s~";
        RadioDispatch("PAT-DOWN RESULT", found, r > 0);
        if (r > 0) PedSpeak(p, "GENERIC_CURSE_MED", "Those aren't mine! Someone must've slipped them in my pocket!");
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
            PedSpeak(p, "GENERIC_CURSE_MED", "Okay chill, I'm not resisting!");
            shiftXP += 10;
        }
        else { p.Task.ClearAll(); p.BlockPermanentEvents = false; }
    }
    private void ToggleEmergencyLights()
    {
        Ped me = Game.Player.Character;
        Vehicle v = me.IsInVehicle() ? me.CurrentVehicle : cruiser;
        if (v == null || !v.Exists()) return;
        v.IsSirenActive = !v.IsSirenActive;
        if (v.IsSirenActive) Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, v.Handle, !sirenAudible);
        RadioDispatch("LIGHTBAR", v.IsSirenActive ? "Emergency Lights ~g~ON~s~" : "Emergency Lights ~r~OFF~s~", false);
    }

    private void ToggleSirenAudio()
    {
        Ped me = Game.Player.Character;
        Vehicle v = me.IsInVehicle() ? me.CurrentVehicle : cruiser;
        if (v == null || !v.Exists()) return;
        sirenAudible = !sirenAudible;
        if (sirenAudible) v.IsSirenActive = true;
        Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, v.Handle, !sirenAudible);
        RadioDispatch("SIREN TONE", sirenAudible ? "Code 3: ~r~Wail ON~s~" : "Code 2: ~y~Silent Lights~s~", false);
    }

    private void HandleTrafficStop()
    {
        Ped me = Game.Player.Character;
        orderExit = false;
        if (stopBlip != null && stopBlip.Exists()) { stopBlip.Delete(); stopBlip = null; }
        if (pulledCar != null && pulledCar.Exists())
        {
            if (pulledCar.Driver != null && pulledCar.Driver.Exists())
            {
                pulledCar.Driver.BlockPermanentEvents = false;
                pulledCar.Driver.Task.CruiseWithVehicle(pulledCar, 15f, DrivingStyle.Normal);
            }
            pulledCar = null;
            status = "In Service";
            RadioDispatch("DISPATCH", callsign + " clear from 10-11, back In Service", false);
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
            status = "On Traffic Stop";
            stopBlip = best.AddBlip();
            stopBlip.Color = BlipColor.Yellow;
            if (me.IsInVehicle())
            {
                me.CurrentVehicle.IsSirenActive = true;
                sirenAudible = false;
                Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, me.CurrentVehicle.Handle, true);
            }
            best.Driver.BlockPermanentEvents = true;
            Vector3 shoulder = best.GetOffsetPosition(new Vector3(4.5f, 18f, 0f));
            OutputArgument outSide = new OutputArgument();
            if (Function.Call< bool >(Hash.GET_POSITION_BY_SIDE_OF_ROAD, shoulder.X, shoulder.Y, shoulder.Z, 0, outSide))
                shoulder = outSide.GetResult< Vector3 >();
            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD, best.Driver.Handle, best.Handle, shoulder.X, shoulder.Y, shoulder.Z, 8f, 0, best.Model.Hash, 786603, 2.0f, true);
            RadioDispatch("10-11 TRAFFIC STOP", callsign + " on stop, plate [" + best.Mods.LicensePlate + "]", false);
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
            RadioDispatch("AGENCY UPDATE", callsign + " assigned to " + agency, false);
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
                RadioDispatch("GARAGE", label + " deployed for " + callsign, false);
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
            status = "In Service"; Game.MaxWantedLevel = 0; Game.Player.WantedLevel = 0;
            EquipGear();
            RadioDispatch("OFFICER STATUS", "Copy " + callsign + ", 10-41 In Service", false);
        }
        else
        {
            status = "Out Of Service"; Game.MaxWantedLevel = 5;
            Function.Call(Hash.SET_PED_AS_COP, Game.Player.Character.Handle, false);
            Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, Game.Player.Character.Handle, true);
            RadioDispatch("OFFICER STATUS", "Copy " + callsign + ", 10-42 Out Of Service", false);
        }
    }

    private void DrawBlueLineHud()
    {
        var badge = new TextElement("| Status: " + (onDuty ? "~g~" : "~y~") + status,
            new PointF(248f, GTA.UI.Screen.Height - 22f), 0.34f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Left);
        badge.Outline = true;
        badge.Draw();

        float cx = (GTA.UI.Screen.Width / 2f) - 148f;
        var card = new ContainerElement(new PointF(cx, 10f), new SizeF(296f, 62f), Color.FromArgb(195, 14, 18, 26));
        var emblem = new ContainerElement(new PointF(8f, 8f), new SizeF(46f, 46f), Color.FromArgb(230, 22, 65, 130));
        emblem.Items.Add(new TextElement("~b~BLR~s~", new PointF(23f, 8f), 0.28f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Center));
        emblem.Items.Add(new TextElement("~y~CAD~s~", new PointF(23f, 23f), 0.24f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Center));
        card.Items.Add(emblem);

        card.Items.Add(new TextElement("~b~DISPATCH~s~  |  " + cadHeader + "  |  XP: ~g~" + shiftXP, new PointF(62f, 6f), 0.28f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Left));
        card.Items.Add(new TextElement("Callsign: ~y~" + callsign + "~s~   Status: " + (onDuty ? "~g~" : "~y~") + status, new PointF(62f, 23f), 0.27f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Left));
        card.Items.Add(new TextElement(cadLine, new PointF(62f, 40f), 0.25f, Color.LightGray, GTA.UI.Font.ChaletLondon, Alignment.Left));
        card.Draw();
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

        if (pool.AreAnyVisible)
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 80, true);

        Function.Call(Hash.REQUEST_IPL, "v_int_40");
        foreach (int dh in allStationDoors)
            Function.Call(Hash.SET_STATE_OF_CLOSEST_DOOR_OF_TYPE, dh, me.Position.X, me.Position.Y, me.Position.Z, false, 0f, false);

        if (pulledCar != null && pulledCar.Exists() && pulledCar.Driver != null && pulledCar.Driver.Exists() && !pulledCar.Driver.IsDead)
        {
            pulledCar.Driver.BlockPermanentEvents = true;
            if (orderExit)
            {
                if (!pulledCar.Driver.IsInVehicle() && !isCuffed)
                    pulledCar.Driver.Task.TurnTo(me);
            }
            else if (pulledCar.Driver.IsInVehicle(pulledCar) && pulledCar.Speed < 3.0f)
                Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, pulledCar.Driver.Handle, pulledCar.Handle, 27, 400);
        }

        if (onDuty)
        {
            Game.Player.WantedLevel = 0;
            Function.Call(Hash.SET_PED_AS_COP, me.Handle, true);
        }

        DrawBlueLineHud();

        if (me.IsInVehicle() && onDuty)
        {
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 85)) ToggleEmergencyLights();
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 47)) ToggleSirenAudio();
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
                    RadioDispatch("ARMORY", "Duty belt, armor & Rifle signed out", false);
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
