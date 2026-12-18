using System;
using System.Collections.Generic;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using LemonUI;
using LemonUI.Menus;

public class LSPatrolAI : Script {
    int nextScan = 0;
    bool gHeld = false;
    ObjectPool pool = new ObjectPool();
    NativeMenu menu = new NativeMenu("STOP THE PED", "MOBILE PATROL");
    Ped target = null; bool follow = false; Random rng = new Random();
    Dictionary<int, string> recs = new Dictionary<int, string>();
    string[] fn = { "Jason", "Alice", "Marcus", "Elena", "Sofia", "Devon", "Carlos", "Maya" };
    string[] ln = { "Bourne", "West", "Garcia", "Miller", "Brooks", "Lopez", "Reed", "Hayes" };

    public LSPatrolAI() {
        var iID = new NativeItem("Ask for ID & Dispatch Check");
        var iEx = new NativeItem("Order Out of Vehicle");
        var iLn = new NativeItem("Lean on Patrol Vehicle");
        var iSt = new NativeItem("Sit on Ground");
        var iFl = new NativeItem("Follow Me / Stay Here");
        var iSr = new NativeItem("Pat Down / Search Ped");
        var iDs = new NativeItem("Dismiss (Free to Go)");

        iID.Activated += (s, e) => { if (Ok()) { Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Beep_Red", "DLC_HEIST_HACKING_SNAKE_SOUNDS", true); GTA.UI.Notification.PostTicker("~b~[DISPATCH MDC]~s~\n" + Rec(target), true); } };
        iEx.Activated += (s, e) => { if (Ok()) { if (target.IsInVehicle()) target.Task.LeaveVehicle(); else target.Task.TurnTo(Game.Player.Character); GTA.UI.Notification.PostTicker("~b~Officer:~s~ Step out and stand right here.", true); } };
        iLn.Activated += (s, e) => { if (!Ok()) return; Vehicle c = World.GetClosestVehicle(Game.Player.Character.Position, 18f); if (c != null) { Vector3 p = c.GetOffsetPosition(new Vector3(1.15f, 0.5f, 0f)); Function.Call(Hash.TASK_START_SCENARIO_AT_POSITION, target.Handle, "WORLD_HUMAN_LEANING", p.X, p.Y, p.Z, c.Heading + 90f, 0, true, true); } else Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, target.Handle, "WORLD_HUMAN_LEANING", 0, true); };
        iSt.Activated += (s, e) => { if (Ok()) Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, target.Handle, "WORLD_HUMAN_PICNIC", 0, true); };
        iFl.Activated += (s, e) => { if (!Ok()) return; follow = !follow; if (follow) target.Task.FollowToOffsetFromEntity(Game.Player.Character, new Vector3(0f, -1.4f, 0f), 1.5f, -1, 1f, true); else { target.Task.ClearAll(); target.Task.StandStill(-1); } };
        iSr.Activated += (s, e) => { if (!Ok()) return; Game.Player.Character.Task.PlayAnimation("amb@prop_human_bum_bin@base", "base", 8f, 1800, AnimationFlags.UpperBodyOnly); GTA.UI.Notification.PostTicker(rng.Next(100) < 35 ? "~r~Found: Unlicensed 9mm & Fake ID" : "~g~Found: Wallet, Phone, Valid ID", true); };
        iDs.Activated += (s, e) => { if (!Ok()) return; follow = false; target.Task.ClearAll(); target.BlockPermanentEvents = false; if (target.LastVehicle != null && target.LastVehicle.Exists()) Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, target.Handle, target.LastVehicle.Handle, 18f, 786603); else Function.Call(Hash.TASK_WANDER_STANDARD, target.Handle, 10f, 10); menu.Visible = false; };

        menu.Add(iID); menu.Add(iEx); menu.Add(iLn); menu.Add(iSt); menu.Add(iFl); menu.Add(iSr); menu.Add(iDs);
        pool.Add(menu);
        Tick += OnTick;
    }

    void OnTick(object s, EventArgs e) {
        pool.Process();
        bool gNow = Game.IsKeyPressed(Keys.G);
        if (gNow && !gHeld) {
            if (!menu.Visible) {
                Ped b = null; float bd = 10f;
                foreach (Ped p in World.GetNearbyPeds(Game.Player.Character, 10f))
                    if (p != null && p.Exists() && p.IsAlive && !p.IsPlayer && p.Position.DistanceTo(Game.Player.Character.Position) < bd) { bd = p.Position.DistanceTo(Game.Player.Character.Position); b = p; }
                if (b != null) { target = b; target.BlockPermanentEvents = true; menu.Visible = true; }
                else GTA.UI.Notification.PostTicker("~y~Walk closer to a driver or ped.", true);
            } else menu.Visible = false;
        }
        gHeld = gNow;
        if (Game.GameTime < nextScan) return;
        nextScan = Game.GameTime + 500;
        Ped me = Game.Player.Character; if (me == null || !me.Exists()) return;
        Ped[] peds = World.GetNearbyPeds(me, 50f); bool gun = false;
        foreach (Ped p in peds) {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue;
            int t = Function.Call<int>(Hash.GET_PED_TYPE, p.Handle); uint w = Function.Call<uint>(Hash.GET_SELECTED_PED_WEAPON, p.Handle);
            if (t != 6 && w != 0xA2719263 && w != 0x3656C8C1 && p.IsInCombat) gun = true;
            if (t != 6 && Function.Call<bool>(Hash.IS_PED_BEING_STUNNED, p.Handle, 0)) { p.BlockPermanentEvents = true; Function.Call(Hash.TASK_HANDS_UP, p.Handle, -1, me.Handle, -1, false); }
        }
        foreach (Ped p in peds) {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue;
            int t = Function.Call<int>(Hash.GET_PED_TYPE, p.Handle);
            if (t == 6) {
                Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, p.Handle, 46, false);
                if (!gun) { uint w = Function.Call<uint>(Hash.GET_SELECTED_PED_WEAPON, p.Handle); if (w != 0x3656C8C1 && w != 0xA2719263) { Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, p.Handle, true); Function.Call(Hash.GIVE_WEAPON_TO_PED, p.Handle, 0x3656C8C1, 100, false, true); } }
            } else if (!gun) Function.Call(Hash.SET_PED_FLEE_ATTRIBUTES, p.Handle, 0, false);
        }
        if (me.IsInVehicle() && me.CurrentVehicle.IsSirenActive)
            foreach (Vehicle v in World.GetNearbyVehicles(me, 30f))
                if (v != null && v.Exists() && v != me.CurrentVehicle && !v.IsSirenActive && v.Driver != null && v.Driver.Exists()) Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, v.Driver.Handle, v.Handle, 27, 1200);
    }

    bool Ok() { return target != null && target.Exists() && !target.IsDead; }
    string Rec(Ped p) { if (recs.ContainsKey(p.Handle)) return recs[p.Handle]; int r = rng.Next(100); string st = r < 20 ? "~r~ACTIVE WARRANT~s~" : (r < 40 ? "~y~Suspended License~s~" : "~g~Valid / Clear~s~"); string s = "Name: " + fn[rng.Next(fn.Length)] + " " + ln[rng.Next(ln.Length)] + " | DOB: " + rng.Next(1, 13).ToString("00") + "/" + rng.Next(1, 29).ToString("00") + "/" + rng.Next(1975, 2005) + "\nStatus: " + st; recs[p.Handle] = s; return s; }
}
