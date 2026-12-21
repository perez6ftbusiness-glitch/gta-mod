using System;
using System.Collections.Generic;
using System.Reflection;
using GTA;
using GTA.Math;
using GTA.Native;
using LemonUI;
using LemonUI.Menus;

namespace PatrolBackup
{
    // Controlled backup: units drive to the nearest road, park, get out, spread around
    // the scene, hold position or follow you on foot, and leave when dismissed.
    public class BackupScript : Script
    {
        enum UnitState { EnRoute, Arrived, OnScene, Following, Leaving }

        class Unit
        {
            public Ped Officer;
            public Vehicle Car;
            public UnitState State;
            public Vector3 Scene;     // where you called backup
            public Vector3 Target;    // road point the car drives to
            public Vector3 Post;      // where this officer stands
            public int StateStart;    // GameTime when the state began
            public bool Guarding;
            public bool WanderSet;
        }

        const int MaxUnits = 4;
        const int EnRouteTimeoutMs = 120000;
        const int EnterCarWarpMs = 12000;    // after this, put the officer in the car directly
        const int LeaveTimeoutMs = 45000;

        readonly ObjectPool pool = new ObjectPool();
        readonly NativeMenu menu = new NativeMenu("PATROL", "Backup");
        readonly List<Unit> units = new List<Unit>();

        public BackupScript()
        {
            var code2 = new NativeItem("Request backup - Code 2", "One unit, careful driving, no siren.");
            var code3 = new NativeItem("Request backup - Code 3", "One unit, lights and siren.");
            var follow = new NativeItem("Officers follow me", "Officers on foot walk behind you.");
            var hold = new NativeItem("Officers hold here", "Officers stand where they are.");
            var cancel = new NativeItem("Cancel backup", "All units return to patrol.");

            code2.Activated += (s, e) => { menu.Visible = false; Request(false); };
            code3.Activated += (s, e) => { menu.Visible = false; Request(true); };
            follow.Activated += (s, e) => { menu.Visible = false; SetFollow(true); };
            hold.Activated += (s, e) => { menu.Visible = false; SetFollow(false); };
            cancel.Activated += (s, e) => { menu.Visible = false; DismissAll(); };

            menu.Add(code2);
            menu.Add(code3);
            menu.Add(follow);
            menu.Add(hold);
            menu.Add(cancel);
            pool.Add(menu);

            Tick += OnTick;
            Aborted += OnAborted;
            HookKeys();

            Say("PatrolBackup loaded - press F10 for the menu");
        }

        // ---------- input ----------

        // The KeyDown event uses a Windows Forms type that does not match this port's
        // ScriptHookVDotNet3 at build time, so it is hooked by reflection instead.
        void HookKeys()
        {
            try
            {
                EventInfo ev = typeof(Script).GetEvent("KeyDown");
                MethodInfo handler = typeof(BackupScript).GetMethod(
                    "OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
                Delegate d = Delegate.CreateDelegate(ev.EventHandlerType, this, handler);
                ev.AddEventHandler(this, d);
            }
            catch (Exception ex)
            {
                Say("PatrolBackup: key hook failed - " + ex.Message);
            }
        }

        void OnKeyDown(object sender, EventArgs e)
        {
            object code = e.GetType().GetProperty("KeyCode").GetValue(e, null);
            if (Convert.ToInt32(code) == 121) ToggleMenu();   // 121 = F10
        }

        void ToggleMenu()
        {
            menu.Visible = !menu.Visible;
        }

        // ---------- requesting backup ----------

        void Request(bool code3)
        {
            if (units.Count >= MaxUnits)
            {
                Say("Maximum units already assigned");
                return;
            }

            Ped player = Game.Player.Character;
            Vector3 scene = player.Position;

            Vector3 spawn = World.GetNextPositionOnStreet(scene.Around(180f));
            if (spawn == Vector3.Zero)
            {
                Say("Dispatch: no road found, try again");
                return;
            }

            // Park on the nearest road, not on your exact spot, so cars stay off lawns.
            Vector3 target = World.GetNextPositionOnStreet(scene);
            if (target == Vector3.Zero) target = scene;

            Model carModel = new Model(VehicleHash.Police2);
            Model copModel = new Model(PedHash.Cop01SMY);
            if (!carModel.Request(2000) || !copModel.Request(2000))
            {
                Say("Dispatch: could not load unit");
                return;
            }

            Vehicle car = World.CreateVehicle(carModel, spawn, (target - spawn).ToHeading());
            if (car == null || !car.Exists())
            {
                Say("Dispatch: could not spawn unit");
                return;
            }

            Ped cop = car.CreatePedOnSeat(VehicleSeat.Driver, copModel);
            if (cop == null || !cop.Exists())
            {
                car.Delete();
                Say("Dispatch: could not spawn officer");
                return;
            }

            carModel.MarkAsNoLongerNeeded();
            copModel.MarkAsNoLongerNeeded();

            // Keep the game's ambient AI from reclaiming or distracting these units.
            car.IsPersistent = true;
            cop.IsPersistent = true;
            cop.BlockPermanentEvents = true;
            cop.AlwaysKeepTask = true;
            cop.Weapons.Give(WeaponHash.Pistol, 100, true, true);
            Function.Call(Hash.SET_PED_RELATIONSHIP_GROUP_HASH, cop.Handle, Game.GenerateHash("COP"));
            Function.Call(Hash.SET_PED_AS_COP, cop.Handle, true);

            // Better driving: top skill, calm unless Code 3.
            Function.Call(Hash.SET_DRIVER_ABILITY, cop.Handle, 1.0f);
            Function.Call(Hash.SET_DRIVER_AGGRESSIVENESS, cop.Handle, code3 ? 0.5f : 0.0f);

            car.IsSirenActive = code3;

            Blip blip = car.AddBlip();
            blip.Color = BlipColor.Blue;
            blip.Name = "Backup";

            // Each unit gets its own spot around the scene so they do not bunch up.
            int slot = units.Count;
            double angle = slot * (Math.PI / 2.0) + Math.PI / 4.0;
            Vector3 post = scene + new Vector3((float)Math.Cos(angle) * 4.5f, (float)Math.Sin(angle) * 4.5f, 0f);
            float ground = World.GetGroundHeight(post);
            if (ground > 0f) post.Z = ground;

            int style = code3 ? 1074528293 : 786603;   // rushed vs normal driving flags
            float speed = code3 ? 22f : 13f;
            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD,
                cop.Handle, car.Handle, target.X, target.Y, target.Z,
                speed, 0, car.Model.Hash, style, 8f, 0f);

            units.Add(new Unit
            {
                Officer = cop,
                Car = car,
                State = UnitState.EnRoute,
                Scene = scene,
                Target = target,
                Post = post,
                StateStart = Game.GameTime
            });

            Say(code3 ? "Backup en route - Code 3" : "Backup en route - Code 2");
        }

        void SetFollow(bool follow)
        {
            Ped player = Game.Player.Character;
            int moved = 0;

            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (!Alive(u)) continue;
                if (u.State == UnitState.EnRoute || u.State == UnitState.Leaving) continue;
                if (u.Officer.IsInVehicle()) continue;

                u.StateStart = Game.GameTime;
                u.Guarding = false;
                Function.Call(Hash.CLEAR_PED_TASKS, u.Officer.Handle);

                if (follow)
                {
                    u.State = UnitState.Following;
                    float side = (i % 2 == 0) ? -1.5f : 1.5f;
                    float back = -2.0f - (i * 1.2f);
                    Function.Call(Hash.TASK_FOLLOW_TO_OFFSET_OF_ENTITY,
                        u.Officer.Handle, player.Handle, side, back, 0f, 1.5f, -1, 2.5f, true);
                }
                else
                {
                    u.State = UnitState.OnScene;
                    u.Post = u.Officer.Position;
                }
                moved++;
            }

            if (moved == 0) Say("No officers on foot yet");
            else Say(follow ? "Officers following" : "Officers holding position");
        }

        void DismissAll()
        {
            if (units.Count == 0)
            {
                Say("No backup units assigned");
                return;
            }

            foreach (Unit u in units)
            {
                if (u.State == UnitState.Leaving) continue;
                if (!Alive(u)) continue;

                u.State = UnitState.Leaving;
                u.StateStart = Game.GameTime;
                u.Guarding = false;
                u.WanderSet = false;

                Function.Call(Hash.CLEAR_PED_TASKS, u.Officer.Handle);
                if (!u.Officer.IsInVehicle(u.Car))
                {
                    u.Officer.Task.EnterVehicle(u.Car, VehicleSeat.Driver);
                }
            }

            Say("Backup released");
        }

        // ---------- per-frame logic ----------

        void OnTick(object sender, EventArgs e)
        {
            pool.Process();

            for (int i = units.Count - 1; i >= 0; i--)
            {
                Unit u = units[i];
                if (!Alive(u))
                {
                    Release(u);
                    units.RemoveAt(i);
                    continue;
                }

                if (Update(u))
                {
                    Release(u);
                    units.RemoveAt(i);
                }
            }
        }

        // Returns true when the unit is finished and should be removed.
        bool Update(Unit u)
        {
            int now = Game.GameTime;

            switch (u.State)
            {
                case UnitState.EnRoute:
                    float dist = u.Car.Position.DistanceTo(u.Target);
                    if (dist < 25f && u.Car.Speed < 3f)
                    {
                        Function.Call(Hash.TASK_LEAVE_VEHICLE, u.Officer.Handle, u.Car.Handle, 0);
                        u.State = UnitState.Arrived;
                        u.StateStart = now;
                    }
                    else if (now - u.StateStart > EnRouteTimeoutMs)
                    {
                        // Stuck somewhere - give up instead of leaving a unit wandering forever.
                        return true;
                    }
                    break;

                case UnitState.Arrived:
                    if (!u.Officer.IsInVehicle())
                    {
                        u.Officer.Task.GoTo(u.Post);
                        u.State = UnitState.OnScene;
                        u.StateStart = now;
                    }
                    break;

                case UnitState.OnScene:
                    if (!u.Guarding && u.Officer.Position.DistanceTo(u.Post) < 2.5f)
                    {
                        u.Officer.Task.GuardCurrentPosition();
                        u.Guarding = true;
                    }
                    else if (!u.Guarding && now - u.StateStart > 15000)
                    {
                        // Could not reach the exact spot - just hold where they are.
                        u.Officer.Task.GuardCurrentPosition();
                        u.Guarding = true;
                    }
                    break;

                case UnitState.Following:
                    // The follow task keeps running on its own.
                    break;

                case UnitState.Leaving:
                    if (!u.WanderSet)
                    {
                        if (u.Officer.IsInVehicle(u.Car))
                        {
                            u.Car.IsSirenActive = false;
                            Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, u.Officer.Handle, u.Car.Handle, 13f, 786603);
                            u.WanderSet = true;
                            u.StateStart = now;
                        }
                        else if (now - u.StateStart > EnterCarWarpMs)
                        {
                            // Walking back failed - put the officer straight into the driver seat.
                            u.Officer.SetIntoVehicle(u.Car, VehicleSeat.Driver);
                        }
                        else if (now - u.StateStart > LeaveTimeoutMs)
                        {
                            return true;
                        }
                    }
                    else if (now - u.StateStart > 20000)
                    {
                        return true;
                    }
                    break;
            }

            return false;
        }

        // ---------- helpers ----------

        static bool Alive(Unit u)
        {
            return u.Officer != null && u.Officer.Exists() && !u.Officer.IsDead
                && u.Car != null && u.Car.Exists();
        }

        // Hand the entities back to the game so they can despawn normally.
        static void Release(Unit u)
        {
            if (u.Officer != null && u.Officer.Exists())
            {
                u.Officer.BlockPermanentEvents = false;
                u.Officer.AlwaysKeepTask = false;
                u.Officer.MarkAsNoLongerNeeded();
            }
            if (u.Car != null && u.Car.Exists())
            {
                if (u.Car.AttachedBlip != null) u.Car.AttachedBlip.Delete();
                u.Car.MarkAsNoLongerNeeded();
            }
        }

        void OnAborted(object sender, EventArgs e)
        {
            foreach (Unit u in units)
            {
                if (u.Officer != null && u.Officer.Exists()) u.Officer.Delete();
                if (u.Car != null && u.Car.Exists()) u.Car.Delete();
            }
            units.Clear();
        }

        static void Say(string text)
        {
            GTA.UI.Screen.ShowSubtitle(text, 3000);
        }
    }
}
