using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GTA;
using GTA.Math;
using GTA.Native;
using LemonUI;
using LemonUI.Menus;

namespace PatrolBackup
{
    public class BackupScript : Script
    {
        enum UnitState { EnRoute, Arrived, OnScene, Following, Leaving }

        class Unit
        {
            public Ped Officer;
            public Vehicle Car;
            public UnitState State;
            public Vector3 Scene;
            public Vector3 Target;
            public Vector3 Post;
            public int StateStart;
            public bool Guarding;
            public bool WanderSet;
        }

        const int MaxUnits = 4;
        const int EnRouteTimeoutMs = 120000;
        const int EnterCarWarpMs = 12000;
        const int LeaveTimeoutMs = 45000;

        readonly ObjectPool pool = new ObjectPool();
        readonly NativeMenu menu = new NativeMenu("PATROL", "Duty & Backup");
        readonly List<Unit> units = new List<Unit>();

        // Duty state
        public bool IsOnDuty;
        public string Callsign = "SAM-44";
        public string Rank = "Officer";
        public int Xp = 0;
        public int Bank = 0;
        public DateTime ShiftStartUtc = DateTime.UtcNow;

        string savePath;

        public BackupScript()
        {
            string baseDir = AppContext.BaseDirectory;
            if (string.IsNullOrEmpty(baseDir)) baseDir = ".";
            savePath = Path.Combine(baseDir, "PatrolDuty.txt");

            LoadDuty();

            var clockIn = new NativeItem("Clock In (" + Callsign + ")", "Start shift. Cops recognize you as a cop.");
            var clockOut = new NativeItem("Clock Out", "End shift and dismiss backup.");
            var code2 = new NativeItem("Request backup - Code 2", "One unit, careful driving, no siren.");
            var code3 = new NativeItem("Request backup - Code 3", "One unit, lights and siren.");
            var follow = new NativeItem("Officers follow me", "Officers on foot walk behind you.");
            var hold = new NativeItem("Officers hold here", "Officers stand where they are.");
            var cancel = new NativeItem("Cancel backup", "All units return to patrol.");

            clockIn.Activated += (s, e) => { menu.Visible = false; ClockIn(); };
            clockOut.Activated += (s, e) => { menu.Visible = false; ClockOut(); };
            code2.Activated += (s, e) => { menu.Visible = false; Request(false); };
            code3.Activated += (s, e) => { menu.Visible = false; Request(true); };
            follow.Activated += (s, e) => { menu.Visible = false; SetFollow(true); };
            hold.Activated += (s, e) => { menu.Visible = false; SetFollow(false); };
            cancel.Activated += (s, e) => { menu.Visible = false; DismissAll(); };

            menu.Add(clockIn);
            menu.Add(clockOut);
            menu.Add(code2);
            menu.Add(code3);
            menu.Add(follow);
            menu.Add(hold);
            menu.Add(cancel);
            pool.Add(menu);

            Tick += OnTick;
            Aborted += OnAborted;
            HookKeys();

            if (IsOnDuty)
            {
                ApplyCopStatus(true);
                Say("PatrolBackup: restored duty - " + Callsign);
            }
            else
            {
                Say("PatrolBackup loaded - press F10 for menu");
            }
        }

        // ---------- duty save/load ----------

        void LoadDuty()
        {
            try
            {
                if (!File.Exists(savePath)) return;
                string[] p = File.ReadAllText(savePath).Split('|');
                if (p.Length < 1) return;

                IsOnDuty = p[0] == "1";
                if (p.Length > 1 && !string.IsNullOrEmpty(p[1])) Callsign = p[1];
                if (p.Length > 2 && !string.IsNullOrEmpty(p[2])) Rank = p[2];
                if (p.Length > 3) int.TryParse(p[3], out Xp);
                if (p.Length > 4) int.TryParse(p[4], out Bank);
                if (p.Length > 5) DateTime.TryParse(p[5], out ShiftStartUtc);
            }
            catch { }
        }

        void SaveDuty()
        {
            try
            {
                string text = (IsOnDuty ? "1" : "0") + "|" + Callsign + "|" + Rank + "|"
                    + Xp + "|" + Bank + "|" + ShiftStartUtc.ToString("O");
                File.WriteAllText(savePath, text);
            }
            catch { }
        }

        // ---------- clock in / out ----------

        void ClockIn()
        {
            if (IsOnDuty)
            {
                Say("Dispatch: " + Callsign + ", you are already 10-8.");
                return;
            }

            IsOnDuty = true;
            ShiftStartUtc = DateTime.UtcNow;
            SaveDuty();

            ApplyCopStatus(true);
            GiveDutyGear();

            PlayRadioBeep();
            Say("Dispatch: " + Callsign + ", show me 10-41. You are on duty.");
        }

        void ClockOut()
        {
            if (!IsOnDuty)
            {
                Say("Dispatch: " + Callsign + ", you are already 10-42.");
                return;
            }

            IsOnDuty = false;
            SaveDuty();

            ApplyCopStatus(false);
            if (units.Count > 0) DismissAllInternal();

            PlayRadioBeep();
            Say("Dispatch: " + Callsign + ", 10-42. Off duty.");
        }

        void ApplyCopStatus(bool on)
        {
            try
            {
                Ped player = Game.Player.Character;
                if (player == null || !player.Exists()) return;

                if (on)
                {
                    Function.Call(Hash.SET_PED_RELATIONSHIP_GROUP_HASH,
                        player.Handle, (Hash)(uint)Game.GenerateHash("COP"));
                    Function.Call(Hash.SET_PED_AS_COP, player.Handle, true);
                    Function.Call(Hash.SET_CAN_ATTACK_FRIENDLY, player.Handle, false, false);
                    Function.Call(Hash.SET_POLICE_IGNORE_PLAYER, Game.Player.Handle, true);
                    Game.Player.WantedLevel = 0;
                }
                else
                {
                    Function.Call(Hash.SET_PED_RELATIONSHIP_GROUP_HASH,
                        player.Handle, (Hash)(uint)Game.GenerateHash("PLAYER"));
                    Function.Call(Hash.SET_PED_AS_COP, player.Handle, false);
                    Function.Call(Hash.SET_POLICE_IGNORE_PLAYER, Game.Player.Handle, false);
                }
            }
            catch { }
        }

        void GiveDutyGear()
        {
            try
            {
                Ped player = Game.Player.Character;
                if (player == null || !player.Exists()) return;

                player.Weapons.Give(WeaponHash.Pistol, 120, false, true);
                player.Weapons.Give(WeaponHash.StunGun, 1, false, true);
                player.Weapons.Give(WeaponHash.Flashlight, 1, false, true);
            }
            catch { }
        }

        // ---------- input ----------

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
            if (!IsOnDuty)
            {
                Say("Dispatch: You are off duty. Clock in first (F10).");
                return;
            }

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

            car.IsPersistent = true;
            cop.IsPersistent = true;
            cop.BlockPermanentEvents = true;
            cop.AlwaysKeepTask = true;
            cop.Weapons.Give(WeaponHash.Pistol, 100, true, true);
            Function.Call(Hash.SET_PED_RELATIONSHIP_GROUP_HASH,
                cop.Handle, (Hash)(uint)Game.GenerateHash("COP"));
            Function.Call(Hash.SET_PED_AS_COP, cop.Handle, true);

            Function.Call(Hash.SET_DRIVER_ABILITY, cop.Handle, 1.0f);
            Function.Call(Hash.SET_DRIVER_AGGRESSIVENESS, cop.Handle, code3 ? 0.5f : 0.0f);

            car.IsSirenActive = code3;

            Blip blip = car.AddBlip();
            blip.Color = BlipColor.Blue;
            blip.Name = "Backup";

            int slot = units.Count;
            double angle = slot * (Math.PI / 2.0) + Math.PI / 4.0;
            Vector3 post = scene + new Vector3(
                (float)Math.Cos(angle) * 4.5f,
                (float)Math.Sin(angle) * 4.5f, 0f);
            float ground = World.GetGroundHeight(post);
            if (ground > 0f) post.Z = ground;

            int style = code3 ? 1074528293 : 786603;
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

            PlayRadioBeep();
            Say(code3 ? "Dispatch: Backup en route - Code 3" : "Dispatch: Backup en route - Code 2");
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
            DismissAllInternal();
            Say("Backup released");
        }

        void DismissAllInternal()
        {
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
        }

        // ---------- per-frame ----------

        void OnTick(object sender, EventArgs e)
        {
            pool.Process();

            if (IsOnDuty && Game.Player.WantedLevel > 0)
            {
                Game.Player.WantedLevel = 0;
            }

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
                        u.Officer.Task.GuardCurrentPosition();
                        u.Guarding = true;
                    }
                    break;

                case UnitState.Following:
                    break;

                case UnitState.Leaving:
                    if (!u.WanderSet)
                    {
                        if (u.Officer.IsInVehicle(u.Car))
                        {
                            u.Car.IsSirenActive = false;
                            Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER,
                                u.Officer.Handle, u.Car.Handle, 13f, 786603);
                            u.WanderSet = true;
                            u.StateStart = now;
                        }
                        else if (now - u.StateStart > EnterCarWarpMs)
                        {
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

            // Restore player normal state when script unloads; saved file remembers duty.
            ApplyCopStatus(false);
        }

        static void PlayRadioBeep()
        {
            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Beep_Red", "DLC_HEIST_HACKING_SNAKE_SOUNDS", true);
        }

        static void Say(string text)
        {
            GTA.UI.Screen.ShowSubtitle(text, 3000);
        }
    }
}
