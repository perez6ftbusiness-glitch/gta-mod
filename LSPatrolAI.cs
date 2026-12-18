using System;
using System.Collections;
using System.IO;
using GTA;
using GTA.Math;
using GTA.Native;
using LemonUI;
using LemonUI.Menus;

public class LSPatrolAI : Script {
    int nextScan = 0, nextCall = 150000, qIdx = 0, cIdx = 0, ptStage = 0;
    bool gHeld = false, f10Held = false, hHeld = false, follow = false, onCall = false, onDuty = false;
    ObjectPool pool = new ObjectPool(); NativeMenu menu = new NativeMenu("LSPATROL AI v5.1", "2-IN-1 PATROL SUITE");
    Ped target = null, cuffed = null, callPed = null, partner = null, bkCop = null, ptCop = null;
    Vehicle stoppedCar = null, callCar = null, myCruiser = null, bkCar = null, ptCar = null;
    Blip stopBlip = null, callBlip = null; ArrayList stBlips = new ArrayList();
    Random rng = new Random(); Hashtable recs = new Hashtable();
    ArrayList qs = new ArrayList(), chgs = new ArrayList();
    string[] fn = { "Jason", "Alice", "Marcus", "Elena", "Sofia", "Devon", "Carlos", "Maya" };
    string[] ln = { "Bourne", "West", "Garcia", "Miller", "Brooks", "Lopez", "Reed", "Hayes" };
    Vector3[] stations = { new Vector3(428f, -981f, 30f), new Vector3(638f, 1f, 82f), new Vector3(-1108f, -845f, 19f), new Vector3(826f, -1290f, 28f), new Vector3(360f, -1584f, 29f), new Vector3(1853f, 3686f, 34f), new Vector3(-448f, 6008f, 31f) };

    public LSPatrolAI() {
        LoadIniData();
        var iDuty = new NativeItem("Go On / Off Duty (Uniform + Car + Stations)");
        var iCall = new NativeItem("Request Realistic Callout");
        var iID = new NativeItem("Ask for ID & Dispatch Check");
        var iQ = new NativeItem("Ask Suspect Question (LSPatrol DB)");
        var iTest = new NativeItem("Breathalyzer & Drug Swab");
        var iCite = new NativeItem("Cycle & Issue Charge (37 Charges)");
        var iEx = new NativeItem("Order Out of Vehicle");
        var iLn = new NativeItem("Lean on Patrol Vehicle");
        var iSt = new NativeItem("Sit on Ground");
        var iFl = new NativeItem("Follow Me / Stay Here");
        var iSr = new NativeItem("Pat Down / Search Ped");
        var iArrCar = new NativeItem("Arrest & Put in My Cruiser");
        var iArrPt = new NativeItem("Arrest & Call Prisoner Transport");
        var iBook = new NativeItem("Book Suspect at Police Station");
        var iBk = new NativeItem("Call Smart Non-Lethal Backup");
        var iDs = new NativeItem("Dismiss / Code 4 Scene");
        iDuty.Activated += (s, e) => { ToggleDuty(); menu.Visible = false; };
        iCall.Activated += (s, e) => { StartCallout(); menu.Visible = false; };
        iID.Activated += (s, e) => { if (Ok()) { Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Beep_Red", "DLC_HEIST_HACKING_SNAKE_SOUNDS", true); GTA.UI.Notification.PostTicker("~b~[DISPATCH MDC]~s~\n" + Rec(target), true); } };
        iQ.Activated += (s, e) => { if (!Ok()) return; string line = qs.Count == 0 ? "~b~Officer:~s~ Where are you heading tonight?\n~w~Suspect:~s~ Just heading home, officer." : (string)qs[qIdx % qs.Count]; GTA.UI.Notification.PostTicker(line, true); qIdx++; };
        iTest.Activated += (s, e) => { if (Ok()) GTA.UI.Notification.PostTicker(25 > rng.Next(100) ? "~r~[TEST]~s~ BAC: 0.14% (OVER LIMIT) | Swab: Positive" : "~g~[TEST]~s~ BAC: 0.00% (Clear) | Swab: Negative", true); };
        iCite.Activated += (s, e) => { if (!Ok()) return; string ch = chgs.Count == 0 ? "Speeding / Reckless Driving ($250)" : (string)chgs[cIdx % chgs.Count]; Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET", true); GTA.UI.Notification.PostTicker("~b~[CITATION ISSUED]~s~\n" + ch, true); cIdx++; };
        iEx.Activated += (s, e) => { if (Ok()) { if (target.IsInVehicle()) { target.Task.LeaveVehicle(); GTA.UI.Notification.PostTicker("~b~Officer:~s~ Step out of the vehicle for me.", true); } else { target.Task.TurnTo(Game.Player.Character); GTA.UI.Notification.PostTicker("~b~Suspect:~s~ Standing right here officer.", true); } } };
        iLn.Activated += (s, e) => { if (!Ok()) return; Vehicle c = World.GetClosestVehicle(Game.Player.Character.Position, 18f); if (c != null) { Vector3 p = c.GetOffsetPosition(new Vector3(1.15f, 0.5f, 0f)); Function.Call(Hash.TASK_START_SCENARIO_AT_POSITION, target.Handle, "WORLD_HUMAN_LEANING", p.X, p.Y, p.Z, c.Heading + 90f, 0, true, true); } else Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, target.Handle, "WORLD_HUMAN_LEANING", 0, true); };
        iSt.Activated += (s, e) => { if (Ok()) Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, target.Handle, "WORLD_HUMAN_PICNIC", 0, true); };
        iFl.Activated += (s, e) => { if (!Ok()) return; follow = !follow; if (follow) target.Task.FollowToOffsetFromEntity(Game.Player.Character, new Vector3(0f, -1.4f, 0f), 1.5f, -1, 1f, true); else { target.Task.ClearAll(); target.Task.StandStill(-1); } };
        iSr.Activated += (s, e) => { if (!Ok()) return; Game.Player.Character.Task.PlayAnimation("amb@prop_human_bum_bin@base", "base", 8f, 1800, AnimationFlags.UpperBodyOnly); GTA.UI.Notification.PostTicker(35 > rng.Next(100) ? "~r~[SEARCH]~s~ Found: Unlicensed 9mm & Fake ID" : "~g~[SEARCH]~s~ Found: Wallet, Phone, Valid ID", true); };
        iArrCar.Activated += (s, e) => { if (!Ok()) return; CuffSuspect(target); Vehicle v = Game.Player.Character.LastVehicle != null ? Game.Player.Character.LastVehicle : myCruiser; if (v != null && v.Exists()) { target.Task.EnterVehicle(v, VehicleSeat.RightRear, 8000, 1.5f); GTA.UI.Notification.PostTicker("~b~[ARREST]~s~ Suspect cuffed! Drive to any ~b~Blue Shield~s~ station on your map to book.", true); } EndCall(); menu.Visible = false; };
        iArrPt.Activated += (s, e) => { if (!Ok()) return; CuffSuspect(target); Ped me = Game.Player.Character; if (ptCar != null && ptCar.Exists()) ptCar.Delete(); if (ptCop != null && ptCop.Exists()) ptCop.Delete(); Vector3 sp = World.GetNextPositionOnStreet(me.GetOffsetPosition(new Vector3(0f, -35f, 0f))); ptCar = World.CreateVehicle(VehicleHash.Police2, sp, me.Heading); if (ptCar != null) { ptCar.IsSirenActive = true; ptCop = ptCar.CreatePedOnSeat(VehicleSeat.Driver, PedHash.Cop01SMY); if (ptCop != null) { Vector3 pk = me.GetOffsetPosition(new Vector3(2.4f, -9f, 0f)); Function.Call(Hash.TASK_VEHICLE_PARK, ptCop.Handle, ptCar.Handle, pk.X, pk.Y, pk.Z, me.Heading, 1, 16f, true); ptStage = 1; } } EndCall(); GTA.UI.Notification.PostTicker("~b~[DISPATCH]~s~ Suspect cuffed! Prisoner Transport unit en route to your location.", true); menu.Visible = false; };
        iBook.Activated += (s, e) => { Ped me = Game.Player.Character; bool near = false; foreach (Vector3 st in stations) if (Math.Sign(30f - me.Position.DistanceTo(st)) == 1) near = true; if (!near) { GTA.UI.Notification.PostTicker("~y~Drive to any Blue Shield Police Station on your map first.", true); return; } if (cuffed != null && cuffed.Exists()) { cuffed.Delete(); cuffed = null; } if (Ok()) { target.Delete(); target = null; } Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET", true); GTA.UI.Notification.PostTicker("~g~[BOOKING COMPLETE]~s~ Suspect processed into LSPD custody. Code 4!", true); menu.Visible = false; };
        iBk.Activated += (s, e) => { Ped me = Game.Player.Character; if (bkCar != null && bkCar.Exists()) bkCar.Delete(); if (bkCop != null && bkCop.Exists()) bkCop.Delete(); Vector3 sp = World.GetNextPositionOnStreet(me.GetOffsetPosition(new Vector3(2.5f, -32f, 0f))); bkCar = World.CreateVehicle(VehicleHash.Police3, sp, me.Heading); if (bkCar != null) { bkCar.IsSirenActive = true; bkCop = bkCar.CreatePedOnSeat(VehicleSeat.Driver, PedHash.Cop01SMY); if (bkCop != null) { Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, bkCop.Handle, true); Function.Call(Hash.GIVE_WEAPON_TO_PED, bkCop.Handle, 0x3656C8C1, 100, false, true); Vector3 pk = me.GetOffsetPosition(new Vector3(2.2f, -10f, 0f)); Function.Call(Hash.TASK_VEHICLE_PARK, bkCop.Handle, bkCar.Handle, pk.X, pk.Y, pk.Z, me.Heading, 1, 15f, true); } } GTA.UI.Notification.PostTicker("~b~[DISPATCH]~s~ Backup unit pulling up behind your cruiser.", true); menu.Visible = false; };
        iDs.Activated += (s, e) => { if (Ok()) { follow = false; target.Task.ClearAll(); Function.Call(Hash.SET_ENABLE_HANDCUFFS, target.Handle, false); target.BlockPermanentEvents = false; if (stopBlip != null) { stopBlip.Delete(); stopBlip = null; } Vehicle v = stoppedCar != null ? stoppedCar : target.LastVehicle; stoppedCar = null; if (v != null && v.Exists()) { Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, v.Handle, 0, false); Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, v.Handle, 1, false); Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, target.Handle, v.Handle, 18f, 786603); } else Function.Call(Hash.TASK_WANDER_STANDARD, target.Handle, 10f, 10); } if (bkCop != null && bkCop.Exists()) { bkCop.Delete(); bkCop = null; } if (bkCar != null && bkCar.Exists()) { bkCar.Delete(); bkCar = null; } EndCall(); GTA.UI.Notification.PostTicker("~g~[DISPATCH]~s~ Scene cleared. Code 4.", true); menu.Visible = false; };
        menu.Add(iDuty); menu.Add(iCall); menu.Add(iID); menu.Add(iQ); menu.Add(iTest); menu.Add(iCite); menu.Add(iEx); menu.Add(iLn); menu.Add(iSt); menu.Add(iFl); menu.Add(iSr); menu.Add(iArrCar); menu.Add(iArrPt); menu.Add(iBook); menu.Add(iBk); menu.Add(iDs);
        pool.Add(menu); Tick += OnTick;
    }
    void CuffSuspect(Ped p) {
        follow = false; cuffed = p; p.BlockPermanentEvents = true; p.Task.ClearAll();
        Function.Call(Hash.REQUEST_ANIM_DICT, "mp_arrest_paired"); Function.Call(Hash.REQUEST_ANIM_DICT, "mp_arresting");
        Game.Player.Character.Task.PlayAnimation("mp_arrest_paired", "cop_p2_back_right", 8f, 2200, AnimationFlags.UpperBodyOnly);
        Function.Call(Hash.SET_ENABLE_HANDCUFFS, p.Handle, true);
        p.Task.PlayAnimation("mp_arresting", "idle", 8f, -1, AnimationFlags.Loop | AnimationFlags.UpperBodyOnly | AnimationFlags.Secondary);
    }
    void LoadIniData() {
        string dir = "scripts\\LSPatrol\\";
        if (File.Exists(dir + "dialogue.ini")) foreach (string l in File.ReadAllLines(dir + "dialogue.ini")) if (l.Contains("=") && !l.StartsWith("[") && !l.StartsWith(";")) qs.Add("~b~Dialogue:~s~ " + l.Split('=')[1].Trim());
        if (File.Exists(dir + "charges.ini")) foreach (string l in File.ReadAllLines(dir + "charges.ini")) if (l.Contains("=") && !l.StartsWith("[") && !l.StartsWith(";")) chgs.Add(l.Split('=')[0].Trim() + " ($" + l.Split('=')[1].Trim() + ")");
    }
    void ToggleDuty() {
        Ped me = Game.Player.Character; onDuty = !onDuty;
        if (onDuty) {
            Game.Player.ChangeModel(PedHash.Cop01SMY); me = Game.Player.Character; Game.Player.IgnoredByPolice = true;
            Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x3656C8C1, 100, false, true); Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x678B81B1, 1, false, false); Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x5EF9FEC4, 120, false, false);
            if (!me.IsInVehicle()) { if (myCruiser != null && myCruiser.Exists()) myCruiser.Delete(); myCruiser = World.CreateVehicle(VehicleHash.Police3, me.GetOffsetPosition(new Vector3(3.2f, 2f, 0f)), me.Heading); }
            if (partner != null && partner.Exists()) partner.Delete();
            partner = World.CreatePed(PedHash.Cop01SMY, me.GetOffsetPosition(new Vector3(-1.8f, 0f, 0f)));
            if (partner != null) { partner.RelationshipGroup = me.RelationshipGroup; Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, partner.Handle, true); Function.Call(Hash.GIVE_WEAPON_TO_PED, partner.Handle, 0x3656C8C1, 100, false, true); }
            foreach (Vector3 st in stations) { Blip b = World.CreateBlip(st); b.Sprite = BlipSprite.PoliceStation; b.Color = BlipColor.Blue; b.Name = "Police Station"; stBlips.Add(b); }
            GTA.UI.Notification.PostTicker("~b~[LSPATROL AI v5.1]~s~ On Duty! Police stations marked on map.", true);
        } else { Game.Player.IgnoredByPolice = false; foreach (Blip b in stBlips) if (b != null && b.Exists()) b.Delete(); stBlips.Clear(); if (partner != null && partner.Exists()) { partner.Delete(); partner = null; } GTA.UI.Notification.PostTicker("~y~[LSPATROL AI v5.1]~s~ Off Duty.", true); }
    }
    void StartCallout() { EndCall(); Vector3 sp = World.GetNextPositionOnStreet(Game.Player.Character.Position.Around(180f)); int type = rng.Next(3); if (type == 0) { callPed = World.CreatePed(PedHash.Business01AMY, sp); if (callPed != null) { callPed.BlockPermanentEvents = true; callBlip = callPed.AddBlip(); callBlip.Color = BlipColor.Yellow; callBlip.ShowRoute = true; onCall = true; target = callPed; GTA.UI.Notification.PostTicker("~b~[10-50 DISTURBANCE]~s~ Agitated individual reported. Respond Code 2.", true); } } else if (type == 1) { callCar = World.CreateVehicle(VehicleHash.Primo, sp); if (callCar != null) { callPed = callCar.CreatePedOnSeat(VehicleSeat.Driver, PedHash.Hipster01AMY); if (callPed != null) callPed.BlockPermanentEvents = true; callBlip = callCar.AddBlip(); callBlip.Color = BlipColor.Yellow; callBlip.ShowRoute = true; onCall = true; target = callPed; stoppedCar = callCar; GTA.UI.Notification.PostTicker("~b~[10-11 SUSPICIOUS VEHICLE]~s~ Idling sedan reported. Check ID & sobriety.", true); } } else { callCar = World.CreateVehicle(VehicleHash.Comet2, sp); if (callCar != null) { callPed = callCar.CreatePedOnSeat(VehicleSeat.Driver, PedHash.Vinewood02AMY); if (callPed != null) { callPed.BlockPermanentEvents = true; Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, callPed.Handle, callCar.Handle, 38f, 786468); } callBlip = callCar.AddBlip(); callBlip.Color = BlipColor.Red; callBlip.ShowRoute = true; onCall = true; target = callPed; GTA.UI.Notification.PostTicker("~r~[10-80 RECKLESS DRIVER]~s~ Sports car clocked at 110+ mph. Respond Code 3.", true); } } nextCall = Game.GameTime + 240000; }
    void EndCall() { onCall = false; if (callBlip != null) { callBlip.Delete(); callBlip = null; } }
    void OnTick(object s, EventArgs e) {
        pool.Process(); Ped me = Game.Player.Character; if (me == null || !me.Exists()) return;
        bool f10 = Function.Call< bool >(Hash.IS_CONTROL_PRESSED, 0, 57); if (f10 && !f10Held) ToggleDuty(); f10Held = f10;
        bool hNow = me.IsInVehicle() && Function.Call< bool >(Hash.IS_CONTROL_PRESSED, 0, 86);
        if (hNow && !hHeld) {
            if (stoppedCar != null && stoppedCar.Exists()) { if (stopBlip != null) { stopBlip.Delete(); stopBlip = null; } if (stoppedCar.Driver != null && stoppedCar.Driver.Exists()) { stoppedCar.Driver.BlockPermanentEvents = false; Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, stoppedCar.Handle, 0, false); Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, stoppedCar.Handle, 1, false); Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, stoppedCar.Driver.Handle, stoppedCar.Handle, 18f, 786603); } stoppedCar = null; GTA.UI.Notification.PostTicker("~g~Traffic stop cleared.", true); }
            else { Vehicle v = World.GetClosestVehicle(me.CurrentVehicle.GetOffsetPosition(new Vector3(0f, 8.5f, 0f)), 7.5f); if (v != null && v != me.CurrentVehicle && v.Driver != null && v.Driver.Exists()) { stoppedCar = v; target = v.Driver; target.BlockPermanentEvents = true; Vector3 curb = v.GetOffsetPosition(new Vector3(3.2f, 14f, 0f)); Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, v.Handle, 0, true); Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, v.Handle, 1, true); Function.Call(Hash.TASK_VEHICLE_PARK, target.Handle, v.Handle, curb.X, curb.Y, curb.Z, v.Heading, 1, 18f, true); stopBlip = v.AddBlip(); stopBlip.Color = BlipColor.Yellow; me.CurrentVehicle.IsSirenActive = true; GTA.UI.Notification.PostTicker("~b~[DISPATCH]~s~ Pulling over " + v.DisplayName + " to curb. Approach and press ~y~G~s~.", true); } }
        }
        hHeld = hNow;
        bool gNow = Function.Call< bool >(Hash.IS_CONTROL_PRESSED, 0, 47);
        if (gNow && !gHeld) { if (!menu.Visible) { if (!me.IsInVehicle()) { Ped b = null; float bd = 9f; foreach (Ped p in World.GetNearbyPeds(me, 9f)) if (p != null && p.Exists() && p.IsAlive && !p.IsPlayer && p != partner && p != bkCop && p != ptCop && Math.Sign(bd - p.Position.DistanceTo(me.Position)) == 1) { bd = p.Position.DistanceTo(me.Position); b = p; } if (b != null) { target = b; target.BlockPermanentEvents = true; } } menu.Visible = true; } else menu.Visible = false; }
        gHeld = gNow; if (onDuty && !onCall && Math.Sign(Game.GameTime - nextCall) == 1) StartCallout();
        if (Math.Sign(nextScan - Game.GameTime) == 1) return; nextScan = Game.GameTime + 500;
        if (partner != null && partner.Exists()) { if (me.IsInVehicle()) { if (!partner.IsInVehicle(me.CurrentVehicle) && Math.Sign(18f - partner.Position.DistanceTo(me.Position)) == 1) Function.Call(Hash.TASK_ENTER_VEHICLE, partner.Handle, me.CurrentVehicle.Handle, 10000, 0, 2f, 1, 0); } else { if (partner.IsInVehicle()) partner.Task.LeaveVehicle(); else if (Math.Sign(partner.Position.DistanceTo(me.Position) - 3.5f) == 1) partner.Task.FollowToOffsetFromEntity(me, new Vector3(-1.2f, -1.2f, 0f), 2f, -1, 1.5f, true); } }
        if (bkCar != null && bkCar.Exists() && bkCop != null && bkCop.Exists() && bkCop.IsInVehicle(bkCar) && Math.Sign(14f - bkCar.Position.DistanceTo(me.Position)) == 1) { bkCar.IsSirenActive = false; bkCop.Task.LeaveVehicle(); bkCop.Task.FollowToOffsetFromEntity(me, new Vector3(1.8f, -2f, 0f), 2f, -1, 1.5f, true); }
        if (ptCar != null && ptCar.Exists() && ptCop != null && ptCop.Exists()) {
            if (ptStage == 1 && Math.Sign(15f - ptCar.Position.DistanceTo(me.Position)) == 1) { ptCar.IsSirenActive = false; ptCop.Task.LeaveVehicle(); if (cuffed != null && cuffed.Exists()) { ptCop.Task.GoTo(cuffed); cuffed.Task.EnterVehicle(ptCar, VehicleSeat.RightRear, 10000, 1.5f); } ptStage = 2; }
            else if (ptStage == 2 && cuffed != null && cuffed.Exists() && cuffed.IsInVehicle(ptCar)) { ptCop.Task.EnterVehicle(ptCar, VehicleSeat.Driver, 8000, 2f); ptStage = 3; }
            else if (ptStage == 3 && ptCop.IsInVehicle(ptCar)) { Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, ptCop.Handle, ptCar.Handle, 22f, 786603); ptStage = 0; cuffed = null; }
        }
        Ped[] peds = World.GetNearbyPeds(me, 55f); bool gun = false;
        foreach (Ped p in peds) { if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue; int t = Function.Call< int >(Hash.GET_PED_TYPE, p.Handle); uint w = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, p.Handle); if (t != 6 && w != 0xA2719263 && w != 0x3656C8C1 && p.IsInCombat) gun = true; if (t != 6 && (Function.Call< bool >(Hash.IS_PED_BEING_STUNNED, p.Handle, 0) || (!gun && me.IsAiming && Function.Call< bool >(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player.Handle, p.Handle)))) { p.BlockPermanentEvents = true; Function.Call(Hash.TASK_HANDS_UP, p.Handle, -1, me.Handle, -1, false); } }
        foreach (Ped p in peds) { if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue; int t = Function.Call< int >(Hash.GET_PED_TYPE, p.Handle); if (t == 6) { Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, p.Handle, 46, false); if (!gun) { uint w = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, p.Handle); if (w != 0x3656C8C1 && w != 0xA2719263) { Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, p.Handle, true); Function.Call(Hash.GIVE_WEAPON_TO_PED, p.Handle, 0x3656C8C1, 100, false, true); } } } else if (!gun) Function.Call(Hash.SET_PED_FLEE_ATTRIBUTES, p.Handle, 0, false); }
        if (me.IsInVehicle() && me.CurrentVehicle.IsSirenActive) foreach (Vehicle v in World.GetNearbyVehicles(me, 32f)) if (v != null && v.Exists() && v != me.CurrentVehicle && v != stoppedCar && v != bkCar && v != ptCar && !v.IsSirenActive && v.Driver != null && v.Driver.Exists()) Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, v.Driver.Handle, v.Handle, 27, 1200);
    }
    bool Ok() { return target != null && target.Exists() && !target.IsDead; }
    string Rec(Ped p) { if (recs.ContainsKey(p.Handle)) return (string)recs[p.Handle]; int r = rng.Next(100); string st = Math.Sign(20 - r) == 1 ? "~r~ACTIVE WARRANT~s~" : (Math.Sign(40 - r) == 1 ? "~y~Suspended License~s~" : "~g~Valid / Clear~s~"); string s = "Name: " + fn[rng.Next(fn.Length)] + " " + ln[rng.Next(ln.Length)] + " | DOB: " + rng.Next(1, 13).ToString("00") + "/" + rng.Next(1, 29).ToString("00") + "/" + rng.Next(1975, 2005) + "\nStatus: " + st; recs[p.Handle] = s; return s; }
}


