using System;
using System.Collections;
using GTA;
using GTA.Math;
using GTA.Native;
using LemonUI;
using LemonUI.Menus;

public class LSPatrolAI : Script {
    int nextScan = 0, nextCall = 120000, qIdx = 0;
    bool gHeld = false, f10Held = false, hHeld = false, follow = false, onCall = false, onDuty = false;
    ObjectPool pool = new ObjectPool(); NativeMenu menu = new NativeMenu("LSPATROL AI", "DUTY & INTERACTION");
    Ped target = null, callPed = null, partner = null, bkCop = null;
    Vehicle stoppedCar = null, callCar = null, myCruiser = null, bkCar = null;
    Blip stopBlip = null, callBlip = null; Random rng = new Random(); Hashtable recs = new Hashtable();
    string[] fn = { "Jason", "Alice", "Marcus", "Elena", "Sofia", "Devon", "Carlos", "Maya" };
    string[] ln = { "Bourne", "West", "Garcia", "Miller", "Brooks", "Lopez", "Reed", "Hayes" };

    public LSPatrolAI() {
        var iDuty = new NativeItem("Go On / Off Duty (Uniform + Car + Partner)");
        var iCall = new NativeItem("Request Realistic Callout");
        var iID = new NativeItem("Ask for ID & Dispatch Check");
        var iQ = new NativeItem("Ask Suspect Question (Dialogue)");
        var iTest = new NativeItem("Breathalyzer & Drug Swab");
        var iCite = new NativeItem("Issue Citation ($250) / Warning");
        var iEx = new NativeItem("Order Out of Vehicle");
        var iLn = new NativeItem("Lean on Patrol Vehicle");
        var iSt = new NativeItem("Sit on Ground");
        var iFl = new NativeItem("Follow Me / Stay Here");
        var iSr = new NativeItem("Pat Down / Search Ped");
        var iArr = new NativeItem("Arrest & Call Transport");
        var iBk = new NativeItem("Call Smart Non-Lethal Backup");
        var iDs = new NativeItem("Dismiss / Code 4 Scene");
        iDuty.Activated += (s, e) => { ToggleDuty(); menu.Visible = false; };
        iCall.Activated += (s, e) => { StartCallout(); menu.Visible = false; };
        iID.Activated += (s, e) => { if (Ok()) { Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Beep_Red", "DLC_HEIST_HACKING_SNAKE_SOUNDS", true); GTA.UI.Notification.PostTicker("~b~[DISPATCH MDC]~s~\n" + Rec(target), true); } };
        iQ.Activated += (s, e) => { if (!Ok()) return; string[] qs = { "~b~Officer:~s~ Where are you heading tonight?\n~w~Suspect:~s~ Just heading home from work, officer.", "~b~Officer:~s~ Have you had anything to drink or taken any drugs?\n~w~Suspect:~s~ Nothing at all officer, I'm completely sober.", "~b~Officer:~s~ Do you know why I stopped you today?\n~w~Suspect:~s~ My bad officer, I wasn't paying attention to my speed.", "~b~Officer:~s~ Anything illegal in the vehicle I should know about?\n~w~Suspect:~s~ No sir, you're welcome to check." }; GTA.UI.Notification.PostTicker(qs[qIdx % qs.Length], true); qIdx++; };
        iTest.Activated += (s, e) => { if (Ok()) GTA.UI.Notification.PostTicker(25 > rng.Next(100) ? "~r~[TEST]~s~ BAC: 0.14% (OVER LIMIT) | Swab: Positive" : "~g~[TEST]~s~ BAC: 0.00% (Clear) | Swab: Negative", true); };
        iCite.Activated += (s, e) => { if (Ok()) { Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET", true); GTA.UI.Notification.PostTicker("~b~[CITATION]~s~ Issued $250 citation to subject.", true); } };
        iEx.Activated += (s, e) => { if (Ok()) { if (target.IsInVehicle()) { target.Task.LeaveVehicle(); GTA.UI.Notification.PostTicker("~b~Officer:~s~ Step out of the vehicle for me.", true); } else { target.Task.TurnTo(Game.Player.Character); GTA.UI.Notification.PostTicker("~b~Suspect:~s~ Standing right here officer.", true); } } };
        iLn.Activated += (s, e) => { if (!Ok()) return; Vehicle c = World.GetClosestVehicle(Game.Player.Character.Position, 18f); if (c != null) { Vector3 p = c.GetOffsetPosition(new Vector3(1.15f, 0.5f, 0f)); Function.Call(Hash.TASK_START_SCENARIO_AT_POSITION, target.Handle, "WORLD_HUMAN_LEANING", p.X, p.Y, p.Z, c.Heading + 90f, 0, true, true); } else Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, target.Handle, "WORLD_HUMAN_LEANING", 0, true); };
        iSt.Activated += (s, e) => { if (Ok()) Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, target.Handle, "WORLD_HUMAN_PICNIC", 0, true); };
        iFl.Activated += (s, e) => { if (!Ok()) return; follow = !follow; if (follow) target.Task.FollowToOffsetFromEntity(Game.Player.Character, new Vector3(0f, -1.4f, 0f), 1.5f, -1, 1f, true); else { target.Task.ClearAll(); target.Task.StandStill(-1); } };
        iSr.Activated += (s, e) => { if (!Ok()) return; Game.Player.Character.Task.PlayAnimation("amb@prop_human_bum_bin@base", "base", 8f, 1800, AnimationFlags.UpperBodyOnly); GTA.UI.Notification.PostTicker(35 > rng.Next(100) ? "~r~[SEARCH]~s~ Found: Unlicensed 9mm & Fake ID" : "~g~[SEARCH]~s~ Found: Wallet, Phone, Valid ID", true); };
        iArr.Activated += (s, e) => { if (!Ok()) return; follow = false; target.Task.ClearAll(); Function.Call(Hash.TASK_HANDS_UP, target.Handle, -1, Game.Player.Character.Handle, -1, false); EndCall(); GTA.UI.Notification.PostTicker("~b~[DISPATCH]~s~ Suspect detained in cuffs. Code 4.", true); menu.Visible = false; };
        iBk.Activated += (s, e) => { Ped me = Game.Player.Character; if (bkCar != null && bkCar.Exists()) bkCar.Delete(); if (bkCop != null && bkCop.Exists()) bkCop.Delete(); Vector3 sp = World.GetNextPositionOnStreet(me.GetOffsetPosition(new Vector3(0f, -28f, 0f))); bkCar = World.CreateVehicle(VehicleHash.Police3, sp); if (bkCar != null) { bkCar.IsSirenActive = true; bkCop = bkCar.CreatePedOnSeat(VehicleSeat.Driver, PedHash.Cop01SMY); if (bkCop != null) { Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, bkCop.Handle, true); Function.Call(Hash.GIVE_WEAPON_TO_PED, bkCop.Handle, 0x3656C8C1, 100, false, true); bkCop.Task.DriveTo(bkCar, me.GetOffsetPosition(new Vector3(0f, -9f, 0f)), 4f, 16f); } } GTA.UI.Notification.PostTicker("~b~[DISPATCH]~s~ Backup unit arriving behind your cruiser.", true); menu.Visible = false; };
        iDs.Activated += (s, e) => { if (Ok()) { follow = false; target.Task.ClearAll(); target.BlockPermanentEvents = false; if (stopBlip != null) { stopBlip.Delete(); stopBlip = null; } Vehicle v = stoppedCar != null ? stoppedCar : target.LastVehicle; stoppedCar = null; if (v != null && v.Exists()) Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, target.Handle, v.Handle, 18f, 786603); else Function.Call(Hash.TASK_WANDER_STANDARD, target.Handle, 10f, 10); } if (bkCop != null && bkCop.Exists()) { bkCop.Delete(); bkCop = null; } if (bkCar != null && bkCar.Exists()) { bkCar.Delete(); bkCar = null; } EndCall(); GTA.UI.Notification.PostTicker("~g~[DISPATCH]~s~ Scene cleared. Code 4.", true); menu.Visible = false; };
        menu.Add(iDuty); menu.Add(iCall); menu.Add(iID); menu.Add(iQ); menu.Add(iTest); menu.Add(iCite); menu.Add(iEx); menu.Add(iLn); menu.Add(iSt); menu.Add(iFl); menu.Add(iSr); menu.Add(iArr); menu.Add(iBk); menu.Add(iDs);
        pool.Add(menu); Tick += OnTick;
    }
    void ToggleDuty() {
        Ped me = Game.Player.Character; onDuty = !onDuty;
        if (onDuty) {
            Game.Player.ChangeModel(PedHash.Cop01SMY); me = Game.Player.Character; Game.Player.IgnoredByPolice = true;
            Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x3656C8C1, 100, false, true); Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x678B81B1, 1, false, false); Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x5EF9FEC4, 120, false, false);
            if (!me.IsInVehicle()) { if (myCruiser != null && myCruiser.Exists()) myCruiser.Delete(); myCruiser = World.CreateVehicle(VehicleHash.Police3, me.GetOffsetPosition(new Vector3(2.8f, 2f, 0f)), me.Heading); }
            if (partner != null && partner.Exists()) partner.Delete();
            partner = World.CreatePed(PedHash.Cop01SMY, me.GetOffsetPosition(new Vector3(-1.5f, 0f, 0f)));
            if (partner != null) { partner.RelationshipGroup = me.RelationshipGroup; Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, partner.Handle, true); Function.Call(Hash.GIVE_WEAPON_TO_PED, partner.Handle, 0x3656C8C1, 100, false, true); }
            GTA.UI.Notification.PostTicker("~b~[LSPATROL AI]~s~ On Duty! Press ~y~Horn~s~ behind a car to pull over, ~y~G~s~ to interact.", true);
        } else { Game.Player.IgnoredByPolice = false; if (partner != null && partner.Exists()) { partner.Delete(); partner = null; } GTA.UI.Notification.PostTicker("~y~[LSPATROL AI]~s~ Off Duty.", true); }
    }
    void StartCallout() { EndCall(); Vector3 sp = World.GetNextPositionOnStreet(Game.Player.Character.Position.Around(180f)); int type = rng.Next(3); if (type == 0) { callPed = World.CreatePed(PedHash.Business01AMY, sp); if (callPed != null) { callPed.BlockPermanentEvents = true; callBlip = callPed.AddBlip(); callBlip.Color = BlipColor.Yellow; callBlip.ShowRoute = true; onCall = true; target = callPed; GTA.UI.Notification.PostTicker("~b~[10-50 DISTURBANCE]~s~ Agitated individual reported. Respond Code 2.", true); } } else if (type == 1) { callCar = World.CreateVehicle(VehicleHash.Primo, sp); if (callCar != null) { callPed = callCar.CreatePedOnSeat(VehicleSeat.Driver, PedHash.Hipster01AMY); if (callPed != null) callPed.BlockPermanentEvents = true; callBlip = callCar.AddBlip(); callBlip.Color = BlipColor.Yellow; callBlip.ShowRoute = true; onCall = true; target = callPed; stoppedCar = callCar; GTA.UI.Notification.PostTicker("~b~[10-11 SUSPICIOUS VEHICLE]~s~ Idling sedan reported. Check ID & sobriety.", true); } } else { callCar = World.CreateVehicle(VehicleHash.Comet2, sp); if (callCar != null) { callPed = callCar.CreatePedOnSeat(VehicleSeat.Driver, PedHash.Vinewood02AMY); if (callPed != null) { callPed.BlockPermanentEvents = true; Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, callPed.Handle, callCar.Handle, 38f, 786468); } callBlip = callCar.AddBlip(); callBlip.Color = BlipColor.Red; callBlip.ShowRoute = true; onCall = true; target = callPed; GTA.UI.Notification.PostTicker("~r~[10-80 RECKLESS DRIVER]~s~ Sports car clocked at 110+ mph. Respond Code 3.", true); } } nextCall = Game.GameTime + 240000; }
    void EndCall() { onCall = false; if (callBlip != null) { callBlip.Delete(); callBlip = null; } }
    void OnTick(object s, EventArgs e) {
        pool.Process(); Ped me = Game.Player.Character; if (me == null || !me.Exists()) return;
        bool f10 = Function.Call< bool >(Hash.IS_CONTROL_PRESSED, 0, 57); if (f10 && !f10Held) ToggleDuty(); f10Held = f10;
        bool hNow = me.IsInVehicle() && Function.Call< bool >(Hash.IS_CONTROL_PRESSED, 0, 86);
        if (hNow && !hHeld) {
            if (stoppedCar != null && stoppedCar.Exists()) { if (stopBlip != null) { stopBlip.Delete(); stopBlip = null; } if (stoppedCar.Driver != null && stoppedCar.Driver.Exists()) { stoppedCar.Driver.BlockPermanentEvents = false; Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, stoppedCar.Driver.Handle, stoppedCar.Handle, 18f, 786603); } stoppedCar = null; GTA.UI.Notification.PostTicker("~g~Traffic stop cleared.", true); }
            else { Vehicle v = World.GetClosestVehicle(me.CurrentVehicle.GetOffsetPosition(new Vector3(0f, 8.5f, 0f)), 7.5f); if (v != null && v != me.CurrentVehicle && v.Driver != null && v.Driver.Exists()) { stoppedCar = v; target = v.Driver; target.BlockPermanentEvents = true; Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, target.Handle, v.Handle, 27, 60000); stopBlip = v.AddBlip(); stopBlip.Color = BlipColor.Yellow; me.CurrentVehicle.IsSirenActive = true; GTA.UI.Notification.PostTicker("~b~[DISPATCH]~s~ Pulling over " + v.DisplayName + ". Approach on foot and press ~y~G~s~.", true); } }
        }
        hHeld = hNow;
        bool gNow = Function.Call< bool >(Hash.IS_CONTROL_PRESSED, 0, 47);
        if (gNow && !gHeld) { if (!menu.Visible) { if (!me.IsInVehicle()) { Ped b = null; float bd = 9f; foreach (Ped p in World.GetNearbyPeds(me, 9f)) if (p != null && p.Exists() && p.IsAlive && !p.IsPlayer && p != partner && p != bkCop && Math.Sign(bd - p.Position.DistanceTo(me.Position)) == 1) { bd = p.Position.DistanceTo(me.Position); b = p; } if (b != null) { target = b; target.BlockPermanentEvents = true; } } menu.Visible = true; } else menu.Visible = false; }
        gHeld = gNow; if (onDuty && !onCall && Math.Sign(Game.GameTime - nextCall) == 1) StartCallout();
        if (Math.Sign(nextScan - Game.GameTime) == 1) return; nextScan = Game.GameTime + 500;
        if (partner != null && partner.Exists()) { if (me.IsInVehicle()) { if (!partner.IsInVehicle(me.CurrentVehicle) && Math.Sign(15f - partner.Position.DistanceTo(me.Position)) == 1) Function.Call(Hash.TASK_ENTER_VEHICLE, partner.Handle, me.CurrentVehicle.Handle, 8000, 0, 2f, 1, 0); } else { if (partner.IsInVehicle()) partner.Task.LeaveVehicle(); else if (Math.Sign(partner.Position.DistanceTo(me.Position) - 3.5f) == 1) partner.Task.FollowToOffsetFromEntity(me, new Vector3(-1.2f, -1.2f, 0f), 2f, -1, 1.5f, true); } }
        if (bkCar != null && bkCar.Exists() && bkCop != null && bkCop.Exists() && bkCop.IsInVehicle(bkCar) && Math.Sign(13f - bkCar.Position.DistanceTo(me.Position)) == 1) { bkCar.IsSirenActive = false; bkCop.Task.LeaveVehicle(); bkCop.Task.FollowToOffsetFromEntity(me, new Vector3(1.8f, -2f, 0f), 2f, -1, 1.5f, true); }
        Ped[] peds = World.GetNearbyPeds(me, 55f); bool gun = false;
        foreach (Ped p in peds) { if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue; int t = Function.Call< int >(Hash.GET_PED_TYPE, p.Handle); uint w = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, p.Handle); if (t != 6 && w != 0xA2719263 && w != 0x3656C8C1 && p.IsInCombat) gun = true; if (t != 6 && (Function.Call< bool >(Hash.IS_PED_BEING_STUNNED, p.Handle, 0) || (!gun && me.IsAiming && Function.Call< bool >(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player.Handle, p.Handle)))) { p.BlockPermanentEvents = true; Function.Call(Hash.TASK_HANDS_UP, p.Handle, -1, me.Handle, -1, false); } }
        foreach (Ped p in peds) { if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue; int t = Function.Call< int >(Hash.GET_PED_TYPE, p.Handle); if (t == 6) { Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, p.Handle, 46, false); if (!gun) { uint w = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, p.Handle); if (w != 0x3656C8C1 && w != 0xA2719263) { Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, p.Handle, true); Function.Call(Hash.GIVE_WEAPON_TO_PED, p.Handle, 0x3656C8C1, 100, false, true); } } } else if (!gun) Function.Call(Hash.SET_PED_FLEE_ATTRIBUTES, p.Handle, 0, false); }
        if (me.IsInVehicle() && me.CurrentVehicle.IsSirenActive) foreach (Vehicle v in World.GetNearbyVehicles(me, 32f)) if (v != null && v.Exists() && v != me.CurrentVehicle && v != stoppedCar && v != bkCar && !v.IsSirenActive && v.Driver != null && v.Driver.Exists()) Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, v.Driver.Handle, v.Handle, 27, 1200);
    }
    bool Ok() { return target != null && target.Exists() && !target.IsDead; }
    string Rec(Ped p) { if (recs.ContainsKey(p.Handle)) return (string)recs[p.Handle]; int r = rng.Next(100); string st = Math.Sign(20 - r) == 1 ? "~r~ACTIVE WARRANT~s~" : (Math.Sign(40 - r) == 1 ? "~y~Suspended License~s~" : "~g~Valid / Clear~s~"); string s = "Name: " + fn[rng.Next(fn.Length)] + " " + ln[rng.Next(ln.Length)] + " | DOB: " + rng.Next(1, 13).ToString("00") + "/" + rng.Next(1, 29).ToString("00") + "/" + rng.Next(1975, 2005) + "\nStatus: " + st; recs[p.Handle] = s; return s; }
}
