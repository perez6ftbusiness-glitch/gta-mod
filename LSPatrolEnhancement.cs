using System;
using System.Collections;
using System.IO;
using GTA;
using GTA.Math;
using GTA.Native;

public class LSPatrolEnhancement : Script
{
    private bool announced = false, holstered = true, torchOn = false, code4Mode = false;
    private int nextScan = 0, tapTimer = 0, tapCount = 0;
    private uint lastDutyWep = 0x5EF9FEC4;
    private Hashtable aiState = new Hashtable();
    private readonly int[] copDoors = {
        631614199, -1320876379, 185711165, -2023754432,
        -1033001619, 1557126584, -1437850419, 749848321
    };

    public LSPatrolEnhancement()
    {
        try
        {
            string baseDir = Path.GetDirectoryName(typeof(LSPatrolEnhancement).Assembly.Location);
            string logDir = Path.Combine(baseDir, "LSPatrolEnhancement");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(Path.Combine(logDir, "startup.log"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [LOADED] v4.0 Kinetic + Code 4 + Pursuit AI\n");
        }
        catch { }

        Tick += OnTick;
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

    private void KineticHolsterToggle(Ped me)
    {
        Function.Call(Hash.REQUEST_ANIM_DICT, "reaction@intimidation@cop@unarmed");
        me.Task.PlayAnimation("reaction@intimidation@cop@unarmed", "intro", 8f, 650, AnimationFlags.UpperBodyOnly);
        uint cur = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, me.Handle);
        if (cur != 0xA2719263)
        {
            lastDutyWep = cur;
            Function.Call(Hash.SET_CURRENT_PED_WEAPON, me.Handle, 0xA2719263, true);
            holstered = true;
            GTA.UI.Notification.PostTicker("~b~[Kinetic]~s~ Weapon holstered.", true);
        }
        else
        {
            Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, lastDutyWep, 120, false, true);
            Function.Call(Hash.SET_CURRENT_PED_WEAPON, me.Handle, lastDutyWep, true);
            holstered = false;
            GTA.UI.Notification.PostTicker("~b~[Kinetic]~s~ Weapon drawn.", true);
        }
    }
    private void OnTick(object sender, EventArgs e)
    {
        Ped me = Game.Player.Character;
        if (me == null || !me.Exists()) return;

        if (!announced)
        {
            announced = true;
            Function.Call(Hash.REQUEST_IPL, "v_int_40");
            GTA.UI.Notification.PostTicker("~b~[LSPatrol v4.0]~s~ Kinetic + Code 4 + Pursuit AI (~g~Active~s~)\nDouble-tap ~y~Duck/Stealth~s~ = Holster | Aim + ~y~Left~s~ = Code 4 Clear", true);
        }

        if (!me.IsInVehicle())
        {
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 36))
            {
                if (Math.Sign(tapTimer - Game.GameTime) == 1) tapCount++;
                else tapCount = 1;
                tapTimer = Game.GameTime + 420;

                if (tapCount == 2)
                {
                    tapCount = 0;
                    KineticHolsterToggle(me);
                }
            }

            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 47))
            {
                torchOn = !torchOn;
                uint w = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, me.Handle);
                if (w == 0xA2719263)
                {
                    Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x8BB05FD7, 1, false, true);
                    GTA.UI.Notification.PostTicker(torchOn ? "~b~[Kinetic]~s~ Duty Flashlight ~g~ON~s~" : "~b~[Kinetic]~s~ Duty Flashlight ~r~OFF~s~", true);
                }
                else
                {
                    Function.Call(Hash.GIVE_WEAPON_COMPONENT_TO_PED, me.Handle, w, 0x359B7AAE);
                    Function.Call(Hash.GIVE_WEAPON_COMPONENT_TO_PED, me.Handle, w, 0x7BC4CDDC);
                    Function.Call(Hash.SET_FLASH_LIGHT_FADE_DISTANCE, 35f);
                    GTA.UI.Notification.PostTicker(torchOn ? "~b~[Kinetic]~s~ Tactical Light ~g~ON~s~" : "~b~[Kinetic]~s~ Tactical Light ~r~OFF~s~", true);
                }
            }

            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 174) && Function.Call< bool >(Hash.IS_CONTROL_PRESSED, 0, 25))
            {
                code4Mode = true;
                GTA.UI.Notification.PostTicker("~g~[Dispatch] Code 4:~s~ All backup & EMS units clearing scene.", true);
            }
        }

        if (torchOn && !me.IsInVehicle())
            Function.Call(Hash.SET_FLASH_LIGHT_ENABLED, me.Handle, true);

        if (Math.Sign(nextScan - Game.GameTime) == 1) return;
        nextScan = Game.GameTime + 450;

        foreach (int dh in copDoors)
            Function.Call(Hash.SET_STATE_OF_CLOSEST_DOOR_OF_TYPE, dh, me.Position.X, me.Position.Y, me.Position.Z, false, 0f, false);

        Vehicle myCar = me.IsInVehicle() ? me.CurrentVehicle : me.LastVehicle;
        bool inPursuit = me.IsInVehicle() && myCar != null && myCar.IsSirenActive && Math.Sign(myCar.Speed - 17f) == 1;
        bool sceneActive = myCar != null && myCar.Exists() && (myCar.IsSirenActive || Math.Sign(25f - myCar.Position.DistanceTo(me.Position)) == 1);
        bool gunThreat = false;
        Vector3 threatPos = me.Position;

        Ped[] peds = World.GetNearbyPeds(me, 80f);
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
        foreach (Vehicle v in World.GetNearbyVehicles(me, 45f))
        {
            if (v == null || !v.Exists() || v == myCar) continue;
            Ped drv = v.Driver;
            if (drv == null || !drv.Exists() || drv.IsPlayer) continue;

            int drvType = Function.Call< int >(Hash.GET_PED_TYPE, drv.Handle);
            bool isAmb = v.Model.Hash == unchecked((int)0x45D566D0);
            float dist = v.Position.DistanceTo(me.Position);

            if (drvType == 6 || isAmb)
            {
                if (code4Mode)
                {
                    aiState[v.Handle] = 0;
                    v.IsSirenActive = false;
                    drv.BlockPermanentEvents = false;
                    drv.Task.CruiseWithVehicle(v, 16f, DrivingStyle.Normal);
                    continue;
                }

                if (inPursuit && drvType == 6)
                {
                    Function.Call(Hash.SET_DRIVER_AGGRESSIVENESS, drv.Handle, 1.0f);
                    Function.Call(Hash.SET_DRIVER_ABILITY, drv.Handle, 1.0f);
                    continue;
                }

                int vSt = aiState.ContainsKey(v.Handle) ? (int)aiState[v.Handle] : 0;
                if (vSt == 0 && Math.Sign(28f - dist) == 1 && Math.Sign(dist - 13f) == 1 && v.IsSirenActive)
                {
                    aiState[v.Handle] = 1;
                    drv.BlockPermanentEvents = true;
                    Vector3 parkPos = (myCar != null && myCar.Exists())
                        ? myCar.GetOffsetPosition(new Vector3(1.8f, -9.5f, 0f))
                        : me.GetOffsetPosition(new Vector3(1.8f, -9.5f, 0f));
                    float heading = (myCar != null && myCar.Exists()) ? myCar.Heading : me.Heading;
                    Function.Call(Hash.TASK_VEHICLE_PARK, drv.Handle, v.Handle, parkPos.X, parkPos.Y, parkPos.Z, heading, 1, 14f, true);
                }
                else if (vSt != 2 && Math.Sign(14f - dist) == 1 && Math.Sign(5f - v.Speed) == 1)
                {
                    aiState[v.Handle] = 2;
                    v.IsSirenActive = false;
                    foreach (Ped occ in v.Occupants)
                    {
                        if (occ != null && occ.Exists() && !occ.IsPlayer)
                        {
                            aiState[occ.Handle] = 5;
                            occ.BlockPermanentEvents = true;
                            occ.Task.LeaveVehicle();
                        }
                    }
                }
            }
            else if (sceneActive && !inPursuit && Math.Sign(22f - dist) == 1 && Math.Sign(dist - 4f) == 1)
            {
                Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, drv.Handle, v.Handle, 27, 1400);
            }
        }

        if (code4Mode) code4Mode = false;

        foreach (Ped p in peds)
        {
            if (p == null || !p.Exists() || p.IsDead || p.IsPlayer) continue;
            int h = p.Handle;
            int st = aiState.ContainsKey(h) ? (int)aiState[h] : 0;
            int pType = Function.Call< int >(Hash.GET_PED_TYPE, h);
            uint w = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, h);

            if (st == 5)
            {
                if (!p.IsInVehicle() && Math.Sign(p.Position.DistanceTo(me.Position) - 4.5f) == 1)
                {
                    aiState[h] = 6;
                    p.Task.FollowToOffsetFromEntity(me, new Vector3(1.8f, -2.0f, 0f), 2.5f, -1, 1.4f, true);
                }
                continue;
            }
            if (st == 6) continue;

            if (pType == 6)
            {
                Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, h, 46, false);
                Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, h, 0, true);
                Function.Call(Hash.SET_PED_COMBAT_MOVEMENT, h, 2);

                if (IsSwat(p))
                {
                    Function.Call(Hash.SET_PED_ACCURACY, h, 65);
                    Function.Call(Hash.SET_PED_SUFFERS_CRITICAL_HITS, h, false);
                    if (!IsGun(w)) Function.Call(Hash.GIVE_WEAPON_TO_PED, h, 0x83BF0278, 240, false, true);
                }
                else if (!gunThreat && !p.IsInVehicle())
                {
                    if (w != 0x3656C8C1 && w != 0xA2719263)
                    {
                        Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, h, true);
                        Function.Call(Hash.GIVE_WEAPON_TO_PED, h, 0x3656C8C1, 100, false, true);
                    }
                }
                continue;
            }

            if (st == 2) continue;

            bool stunned = Function.Call< bool >(Hash.IS_PED_BEING_STUNNED, h, 0);
            bool aimedAt = !p.IsInVehicle() && me.IsAiming && Function.Call< bool >(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player.Handle, h) && Math.Sign(14f - p.Position.DistanceTo(me.Position)) == 1;

            if (!p.IsInVehicle() && !IsGun(w) && (stunned || (aimedAt && !gunThreat)))
            {
                aiState[h] = 2;
                p.BlockPermanentEvents = true;
                p.Task.ClearAll();
                Function.Call(Hash.REQUEST_ANIM_DICT, "random@arrests@busted");
                p.Task.PlayAnimation("random@arrests@busted", "idle_a", 8f, -1, AnimationFlags.Loop);
                continue;
            }

            if (IsGun(w))
            {
                Function.Call(Hash.SET_PED_ACCURACY, h, 32);
                Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, h, 0, true);
                Function.Call(Hash.SET_PED_COMBAT_MOVEMENT, h, 2);
                continue;
            }

            if (gunThreat && Math.Sign(35f - p.Position.DistanceTo(threatPos)) == 1 && !p.IsInVehicle())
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
