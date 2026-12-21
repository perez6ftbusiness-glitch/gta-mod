using System;
using System.Collections;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using LemonUI;
using LemonUI.Menus;

public class LSPatrolEnhancement : Script
{
    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public KEYBDINPUT ki; public long pad; }
    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private ObjectPool pool = new ObjectPool();
    private NativeMenu padMenu = new NativeMenu("LSPATROL REMOTE", "TOUCH KEYPAD FOR LSPATROL");
    private Hashtable aiState = new Hashtable();
    private int nextScan = 0;
    private bool announced = false, f9WasDown = false;

    private readonly int[] copDoors = {
        631614199, -1320876379, 185711165, -2023754432,
        -1033001619, 1557126584, -1437850419, 749848321
    };

    public LSPatrolEnhancement()
    {
        SetupKeypad();
        Tick += OnTick;
    }

    private void TapKey(byte vk)
    {
        try
        {
            INPUT[] inp = new INPUT[2];
            inp[0].type = 1;
            inp[0].ki.wVk = vk;
            inp[1].type = 1;
            inp[1].ki.wVk = vk;
            inp[1].ki.dwFlags = 2;
            SendInput(2, inp, Marshal.SizeOf(typeof(INPUT)));
        }
        catch (Exception ex)
        {
            Notification.PostTicker("~r~[Key Error]~s~ " + ex.Message, true);
        }
    }

    private void AddKeyBtn(string label, string desc, byte vk)
    {
        var item = new NativeItem(label, desc);
        item.Activated += (s, e) => TapKey(vk);
        padMenu.Add(item);
    }
    private void SetupKeypad()
    {
        pool.Add(padMenu);
        AddKeyBtn("Toggle LSPatrol Duty / Menu (F10)", "Sends F10 to open/close LSPatrol menu.", 0x79);
        AddKeyBtn("Menu UP  ( ^ )", "Move selection up inside LSPatrol menu.", 0x26);
        AddKeyBtn("Menu DOWN  ( v )", "Move selection down inside LSPatrol menu.", 0x28);
        AddKeyBtn("Menu SELECT  ( Enter )", "Confirm highlighted LSPatrol option.", 0x0D);
        AddKeyBtn("Menu BACK  ( Backspace )", "Go back or close LSPatrol submenu.", 0x08);
        AddKeyBtn("Accept Callout  ( Y )", "Accept incoming LSPatrol dispatch call.", 0x59);
        AddKeyBtn("Decline Callout  ( N )", "Decline incoming LSPatrol dispatch call.", 0x4E);
        AddKeyBtn("Force Instant Callout  ( X )", "Request an immediate callout from LSPatrol.", 0x58);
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
    private void OnTick(object sender, EventArgs e)
    {
        pool.Process();
        Ped me = Game.Player.Character;
        if (me == null || !me.Exists()) return;

        if (!announced)
        {
            announced = true;
            Function.Call(Hash.REQUEST_IPL, "v_int_40");
            Notification.PostTicker("~b~[LSPatrol Remote + AI]~s~ Active! Press ~y~F9~s~ for Touch Keypad.", true);
        }

        bool f9Down = (GetAsyncKeyState(0x78) & 0x8000) != 0;
        if (f9Down && !f9WasDown)
            padMenu.Visible = !padMenu.Visible;
        f9WasDown = f9Down;

        if (pool.AreAnyVisible)
            Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 80, true);

        if (Math.Sign(nextScan - Game.GameTime) == 1) return;
        nextScan = Game.GameTime + 450;

        foreach (int dh in copDoors)
            Function.Call(Hash.SET_STATE_OF_CLOSEST_DOOR_OF_TYPE, dh, me.Position.X, me.Position.Y, me.Position.Z, false, 0f, false);

        Vehicle myCar = me.IsInVehicle() ? me.CurrentVehicle : me.LastVehicle;
        bool lightsOn = myCar != null && myCar.Exists() && myCar.IsSirenActive;
        bool gunThreat = false;
        Vector3 threatPos = me.Position;

        Ped[] peds = World.GetNearbyPeds(me, 75f);
        foreach (Ped p in peds)
        {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue;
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
