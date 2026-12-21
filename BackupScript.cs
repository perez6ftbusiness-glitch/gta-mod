using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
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
            public Vector3 ParkSpot;
            public float ParkHeading;
            public Vector3 Post;
            public int StateStart;
            public bool Guarding;
            public bool WanderSet;
            public bool Warped;
            public int Slot;
        }

        const int MaxUnits = 4;
        const int EnRouteTimeoutMs = 90000;
        const int ExitCarTimeoutMs = 6500;
        const int EnterCarWarpMs = 10000;
        const int LeaveTimeoutMs = 40000;

        readonly ObjectPool pool = new ObjectPool();
        readonly NativeMenu menu = new NativeMenu("PATROL", "Duty & Backup");
        readonly List<Unit> units = new List<Unit>();

        public bool IsOnDuty;
        public string Callsign = "SAM-44";
        public string Rank = "Officer";
        public int Xp = 0;
        public int Bank = 0;
        public string OfficerStatus = "10-42 Off Duty";
        public string DispatchMessage = "";
        public int DispatchMessageUntil = 0;
        public DateTime ShiftStartUtc = DateTime.UtcNow;

        string savePath;
        int audioWarnLogged = 0;

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern int mciSendString(string command, StringBuilder returnString, int returnLength, IntPtr hwndCallback);

        const uint SND_ASYNC = 0x0001;
        const uint SND_NODEFAULT = 0x0002;
        const uint SND_FILENAME = 0x00020000;

        public BackupScript()
        {
            string baseDir = AppContext.BaseDirectory;
            if (string.IsNullOrEmpty(baseDir)) baseDir = ".";
            savePath = Path.Combine(baseDir, "PatrolDuty.txt");

            LoadDuty();

            var clockIn = new NativeItem("Clock In (" + Callsign + ")", "Start shift and go 10-8.");
            var clockOut = new NativeItem("Clock Out", "End shift and go 10-42.");
            var code2 = new NativeItem("Request backup - Code 2", "Calm response, curbside park, no siren.");
            var code3 = new NativeItem("Request backup - Code 3", "Lights & siren, curbside park.");
            var follow = new NativeItem("Officers follow me", "Walk behind you in formation.");
            var hold = new NativeItem("Officers hold here", "Hold current position.");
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
                OfficerStatus = "In Service";
                PushDispatch("Dispatch: " + Callsign + ", shift restored. Status In Service.", 4000);
            }
            else
            {
                OfficerStatus = "Off Duty";
                Say("PatrolBackup loaded - F10 for menu");
            }
        }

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

        void ClockIn()
        {
            if (IsOnDuty)
            {
                OfficerStatus = "In Service";
                PlayRadioAudio(null);
                PushDispatch("Dispatch: " + Callsign + ", you are already 10-8.", 3500);
                return;
            }

            IsOnDuty = true;
            ShiftStartUtc = DateTime.UtcNow;
            OfficerStatus = "In Service";
            SaveDuty();

            ApplyCopStatus(true);
            GiveDutyGear();

            PlayRadioAudio("clock_in");
            PushDispatch("Dispatch: " + Callsign + ", show me 10-41. You are now In Service.", 4500);
        }

        void ClockOut()
        {
            if (!IsOnDuty)
            {
                PlayRadioAudio(null);
                PushDispatch("Dispatch: " + Callsign + ", you are already 10-42.", 3500);
                return;
            }

            IsOnDuty = false;
            OfficerStatus = "10-42 Off Duty";
            SaveDuty();

            ApplyCopStatus(false);
            if (units.Count > 0) DismissAllInternal();

            PlayRadioAudio("clock_out");
            PushDispatch("Dispatch: " + Callsign + ", 10-42. Off duty.", 4500);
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
                    Function.Call(Hash.SET_PLAYER_WANTED_LEVEL, Game.Player.Handle, 0, false);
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
            if (Convert.ToInt32(code) == 121) ToggleMenu(); // F10
        }

        void ToggleMenu()
        {
            menu.Visible = !menu.Visible;
        }

        bool FindCurbsideParking(Vector3 scene, int slot, out Vector3 parkSpot, out float parkHeading)
        {
            parkSpot = Vector3.Zero;
            parkHeading = 0f;

            OutputArgument outPos = new OutputArgument();
            OutputArgument outHeading = new OutputArgument();

            bool ok = Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING,
                scene.X, scene.Y, scene.Z,
                outPos, outHeading,
                1, 3.0f, 0);

            Vector3 roadNode = outPos.GetResult<Vector3>();
            float nodeHeading = outHeading.GetResult<float>();

            if (!ok || roadNode == Vector3.Zero)
                return false;

            double rad = nodeHeading * Math.PI / 180.0;
            Vector3 forward = new Vector3((float)(-Math.Sin(rad)), (float)(Math.Cos(rad)), 0f);
            Vector3 right = new Vector3((float)(Math.Cos(rad)), (float)(Math.Sin(rad)), 0f);

            float along = ((slot % 2 == 0) ? 1f : -1f) * (2.5f + (slot / 2) * 7.5f);
            float curbSide = (slot % 2 == 0) ? 3.6f : -3.6f;

            Vector3 guess = roadNode + forward * along + right * curbSide;
            Vector3 sidewalk = World.GetNextPositionOnSidewalk(guess);
            if (sidewalk != Vector3.Zero)
                guess = sidewalk;

            Vector3 spot = guess - right * (curbSide > 0 ? 0.9f : -0.9f);

            World.GetGroundHeight(spot, out float ground);
            if (ground > 0f) spot.Z = ground;

            parkSpot = spot;
            parkHeading = nodeHeading;
            return true;
        }

        void Request(bool code3)
        {
            if (!IsOnDuty)
            {
                PushDispatch("Dispatch: You are off duty. Clock in first (F10).", 3500);
                return;
            }

            if (units.Count >= MaxUnits)
            {
                PushDispatch("Dispatch: Max backup units already assigned.", 3000);
                return;
            }

            Ped player = Game.Player.Character;
            Vector3 scene = player.Position;
            int slot = units.Count;

            if (!FindCurbsideParking(scene, slot, out Vector3 parkSpot, out float parkHeading))
            {
                PushDispatch("Dispatch: No suitable curbside spot found.", 3000);
                return;
            }

            Vector3 spawn = World.GetNextPositionOnStreet(scene.Around(120f + slot * 25f));
            if (spawn == Vector3.Zero)
            {
                PushDispatch("Dispatch: No road found for unit.", 3000);
                return;
            }

            Model carModel = new Model(slot % 2 == 0 ? VehicleHash.Police2 : VehicleHash.Police);
            if (!carModel.Request(2500))
            {
                carModel = new Model(VehicleHash.Police);
                if (!carModel.Request(2500))
                {
                    PushDispatch("Dispatch: Vehicle model failed.", 3000);
                    return;
                }
            }

            Model copModel = new Model(PedHash.Cop01SMY);
            if (!copModel.Request(2500))
            {
                carModel.MarkAsNoLongerNeeded();
                PushDispatch("Dispatch: Officer model failed.", 3000);
                return;
            }

            Vehicle car = World.CreateVehicle(carModel, spawn, (parkSpot - spawn).ToHeading());
            if (car == null || !car.Exists())
            {
                PushDispatch("Dispatch: Spawn failed.", 3000);
                return;
            }

            car.IsPersistent = true;

            Ped cop = car.CreatePedOnSeat(VehicleSeat.Driver, copModel);
            if (cop == null || !cop.Exists())
            {
                car.Delete();
                PushDispatch("Dispatch: Officer spawn failed.", 3000);
                return;
            }

            carModel.MarkAsNoLongerNeeded();
            copModel.MarkAsNoLongerNeeded();

            cop.IsPersistent = true;
            cop.BlockPermanentEvents = true;
            cop.AlwaysKeepTask = true;
            cop.Weapons.Give(WeaponHash.Pistol, 100, true, true);

            Function.Call(Hash.SET_PED_RELATIONSHIP_GROUP_HASH,
                cop.Handle, (Hash)(uint)Game.GenerateHash("COP"));
            Function.Call(Hash.SET_PED_AS_COP, cop.Handle, true);

            Function.Call(Hash.SET_DRIVER_ABILITY, cop.Handle, 1.0f);
            Function.Call(Hash.SET_DRIVER_AGGRESSIVENESS, cop.Handle, code3 ? 0.25f : 0.0f);

            car.IsSirenActive = code3;

            Blip blip = car.AddBlip();
            blip.Color = BlipColor.Blue;
            blip.Name = "Backup";

            Vector3 post = ComputePostNearParking(parkSpot, slot);
            parkHeading = NormalizeHeading(parkHeading);

            int driveStyle = 786603;
            float speed = code3 ? 16f : 11f;

            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE,
                cop.Handle, car.Handle, parkSpot.X, parkSpot.Y, parkSpot.Z,
                speed, driveStyle, 6f);

            units.Add(new Unit
            {
                Officer = cop,
                Car = car,
                State = UnitState.EnRoute,
                Scene = scene,
                ParkSpot = parkSpot,
                ParkHeading = parkHeading,
                Post = post,
                StateStart = Game.GameTime,
                Slot = slot
            });

            OfficerStatus = code3 ? "Priority Response" : "In Service";
            PlayRadioAudio(code3 ? "code3" : "code2");
            PushDispatch(code3
                ? "Dispatch: Code 3 backup en route to your location."
                : "Dispatch: Code 2 backup en route to your location.", 4000);
        }

        Vector3 ComputePostNearParking(Vector3 parkSpot, int slot)
        {
            Vector3 post = parkSpot + new Vector3(
                (slot % 2 == 0 ? 2.2f : -2.2f),
                (slot >= 2 ? -2.0f : 2.0f), 0f);

            Vector3 side = World.GetNextPositionOnSidewalk(post);
            if (side != Vector3.Zero) post = side;

            World.GetGroundHeight(post, out float ground);
            if (ground > 0f) post.Z = ground;
            return post;
        }

        float NormalizeHeading(float h)
        {
            while (h < 0f) h += 360f;
            while (h >= 360f) h -= 360f;
            return h;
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
                    float side = (i % 2 == 0) ? -1.7f : 1.7f;
                    float back = -2.1f - (i * 1.3f);
                    Function.Call(Hash.TASK_FOLLOW_TO_OFFSET_OF_ENTITY,
                        u.Officer.Handle, player.Handle, side, back, 0f, 1.4f, -1, 2.2f, true);
                }
                else
                {
                    u.State = UnitState.OnScene;
                    u.Post = u.Officer.Position;
                }
                moved++;
            }

            if (moved == 0) PushDispatch("Dispatch: No officers on foot yet.", 2500);
            else PushDispatch(follow ? "Dispatch: Officers following you." : "Dispatch: Officers holding position.", 2500);
        }

        void DismissAll()
        {
            if (units.Count == 0)
            {
                PushDispatch("Dispatch: No backup units assigned.", 2500);
                return;
            }
            DismissAllInternal();
            PushDispatch("Dispatch: Backup released, returning to patrol.", 3000);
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
                u.Warped = false;

                Function.Call(Hash.CLEAR_PED_TASKS, u.Officer.Handle);
                if (!u.Officer.IsInVehicle(u.Car))
                    u.Officer.Task.EnterVehicle(u.Car, VehicleSeat.Driver);
            }
        }

        void OnTick(object sender, EventArgs e)
        {
            pool.Process();

            if (IsOnDuty && Function.Call<int>(Hash.GET_PLAYER_WANTED_LEVEL, Game.Player.Handle) > 0)
                Function.Call(Hash.SET_PLAYER_WANTED_LEVEL, Game.Player.Handle, 0, false);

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

            DrawDispatchHud();
        }

        bool Update(Unit u)
        {
            int now = Game.GameTime;

            switch (u.State)
            {
                case UnitState.EnRoute:
                    float dist = u.Car.Position.DistanceTo(u.ParkSpot);
                    if (dist < 14f && u.Car.Speed < 2.5f)
                    {
                        u.Car.IsSirenActive = false;
                        Function.Call(Hash.SET_VEHICLE_ENGINE_ON, u.Car.Handle, false, true, false);
                        Function.Call(Hash.TASK_VEHICLE_PARK, u.Officer.Handle, u.Car.Handle,
                            u.ParkSpot.X, u.ParkSpot.Y, u.ParkSpot.Z, u.ParkHeading, 1, 15f, true);
                        u.State = UnitState.Arrived;
                        u.StateStart = now;
                    }
                    else if (now - u.StateStart > EnRouteTimeoutMs)
                    {
                        Ped player = Game.Player.Character;
                        Vector3 safe = World.GetNextPositionOnSidewalk(player.Position.Around(18f));
                        if (safe != Vector3.Zero)
                        {
                            u.Officer.Position = safe;
                            u.Officer.Task.GoTo(u.Post);
                            u.State = UnitState.OnScene;
                            u.StateStart = now;
                        }
                        else return true;
                    }
                    break;

                case UnitState.Arrived:
                    if (!u.Officer.IsInVehicle())
                    {
                        u.Officer.Task.GoTo(u.Post);
                        u.State = UnitState.OnScene;
                        u.StateStart = now;
                    }
                    else if (now - u.StateStart > ExitCarTimeoutMs)
                    {
                        Function.Call(Hash.CLEAR_PED_TASKS, u.Officer.Handle);
                        u.Officer.SetIntoVehicle(u.Car, VehicleSeat.Driver);
                        Function.Call(Hash.TASK_LEAVE_VEHICLE, u.Officer.Handle, u.Car.Handle, 0);
                        u.State = UnitState.OnScene;
                        u.StateStart = now;
                    }
                    break;

                case UnitState.OnScene:
                    if (!u.Guarding && u.Officer.Position.DistanceTo(u.Post) < 2.4f)
                    {
                        u.Officer.Task.GuardCurrentPosition();
                        u.Guarding = true;
                    }
                    else if (!u.Guarding && now - u.StateStart > 12000)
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
                        if (now - u.StateStart > LeaveTimeoutMs)
                            return true;

                        if (u.Officer.IsInVehicle(u.Car))
                        {
                            u.Car.IsSirenActive = false;
                            Function.Call(Hash.SET_VEHICLE_ENGINE_ON, u.Car.Handle, true, true, false);
                            Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER,
                                u.Officer.Handle, u.Car.Handle, 12f, 786603);
                            u.WanderSet = true;
                            u.StateStart = now;
                        }
                        else if (!u.Warped && now - u.StateStart > EnterCarWarpMs)
                        {
                            u.Officer.SetIntoVehicle(u.Car, VehicleSeat.Driver);
                            u.Warped = true;
                        }
                    }
                    else if (now - u.StateStart > 16000)
                    {
                        return true;
                    }
                    break;
            }

            return false;
        }

        void PushDispatch(string msg, int durationMs)
        {
            DispatchMessage = msg;
            DispatchMessageUntil = Game.GameTime + durationMs;
        }

        void DrawDispatchHud()
        {
            try
            {
                float x = 0.018f;
                float y = 0.62f;
                float w = 0.23f;
                float h = 0.155f;

                DrawRect(x + w / 2f, y + h / 2f, w, h, 10, 14, 22, 185);

                DrawRect(x + 0.024f, y + 0.032f, 0.034f, 0.034f, 200, 25, 25, 235);
                DrawRect(x + 0.024f, y + 0.032f, 0.026f, 0.026f, 25, 70, 160, 245);
                DrawText("911", x + 0.0125f, y + 0.023f, 0.30f, 255, 255, 255, 255);

                DrawText("DISPATCH", x + 0.048f, y + 0.008f, 0.34f, 255, 255, 255, 255);
                DrawText("Officer Status", x + 0.048f, y + 0.032f, 0.29f, 200, 215, 230, 255);

                DrawText("Callsign: " + Callsign, x + 0.012f, y + 0.060f, 0.29f, 235, 240, 245, 255);

                bool priority = OfficerStatus == "Priority Response";
                DrawText("Status: " + OfficerStatus, x + 0.012f, y + 0.082f, 0.29f,
                    priority ? 255 : 170,
                    priority ? 70 : 230,
                    priority ? 70 : 180,
                    255);

                if (!string.IsNullOrEmpty(DispatchMessage) && Game.GameTime < DispatchMessageUntil)
                {
                    DrawText(DispatchMessage, x + 0.012f, y + 0.108f, 0.27f, 255, 255, 255, 255);
                }
            }
            catch { }
        }

        static void DrawRect(float x, float y, float w, float h, int r, int g, int b, int a)
        {
            Function.Call(Hash.DRAW_RECT, x, y, w, h, r, g, b, a);
        }

        static void DrawText(string text, float x, float y, float scale, int r, int g, int b, int a)
        {
            Function.Call(Hash.SET_TEXT_FONT, 0);
            Function.Call(Hash.SET_TEXT_SCALE, scale, scale);
            Function.Call(Hash.SET_TEXT_COLOUR, r, g, b, a);
            Function.Call(Hash.SET_TEXT_OUTLINE);
            Function.Call(Hash.SET_TEXT_DROP_SHADOW);
            Function.Call(Hash.SET_TEXT_WRAP, 0.0f, 0.26f);
            Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text);
            Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, x, y, 0);
        }

        void PlayRadioAudio(string voiceClip)
        {
            try
            {
                Function.Call(Hash.PLAY_SOUND, -1, "Beep_Red", "DLC_HEIST_HACKING_SNAKE_SOUNDS", 1, 0, 1.0f);
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Beep_Green", "DLC_HEIST_HACKING_SNAKE_SOUNDS", true);
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "TIMER_STOP", "HUD_MINI_GAME_SOUNDSET", true);
            }
            catch { }

            if (!string.IsNullOrEmpty(voiceClip))
                PlayDispatchVoice(voiceClip);
        }

        List<string> GetAudioSearchDirs()
        {
            var dirs = new List<string>();
            var roots = new List<string>();

            string baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir)) roots.Add(baseDir);
            try
            {
                string cwd = Environment.CurrentDirectory;
                if (!string.IsNullOrEmpty(cwd)) roots.Add(cwd);
            }
            catch { }

            // Walk up from baseDir up to 5 parents
            if (!string.IsNullOrEmpty(baseDir))
            {
                try
                {
                    DirectoryInfo di = new DirectoryInfo(baseDir);
                    for (int i = 0; i < 5 && di != null; i++)
                    {
                        roots.Add(di.FullName);
                        di = di.Parent;
                    }
                }
                catch { }
            }

            string[] relative = new[]
            {
                Path.Combine("mods", "scripthook", "scripts", "DispatchAudio"),
                Path.Combine("scripthook", "scripts", "DispatchAudio"),
                Path.Combine("scripts", "DispatchAudio"),
                "DispatchAudio",
                Path.Combine("mods", "scripthook", "scripts"),
                Path.Combine("scripts"),
                ""
            };

            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root)) continue;
                foreach (string rel in relative)
                {
                    string combined = string.IsNullOrEmpty(rel)
                        ? root
                        : Path.Combine(root, rel);
                    if (!dirs.Contains(combined))
                        dirs.Add(combined);
                }
            }
            return dirs;
        }

        void PlayDispatchVoice(string clipName)
        {
            try
            {
                List<string> dirs = GetAudioSearchDirs();
                string foundWav = null;

                foreach (string dir in dirs)
                {
                    if (!Directory.Exists(dir)) continue;
                    string wav = Path.Combine(dir, clipName + ".wav");
                    if (File.Exists(wav))
                    {
                        foundWav = wav;
                        break;
                    }
                }

                if (foundWav == null)
                {
                    if (audioWarnLogged == 0)
                    {
                        audioWarnLogged = 1;
                        Say("Audio missing: " + clipName + ".wav (base: " + AppContext.BaseDirectory + ")");
                    }
                    return;
                }

                // Verify real RIFF/WAVE header
                byte[] hdr = new byte[12];
                using (FileStream fs = File.OpenRead(foundWav))
                {
                    if (fs.Read(hdr, 0, 12) < 12)
                    {
                        if (audioWarnLogged == 0)
                        {
                            audioWarnLogged = 1;
                            Say(clipName + ".wav is empty/corrupt");
                        }
                        return;
                    }
                }

                bool isRiffWave = hdr[0] == 'R' && hdr[1] == 'I' && hdr[2] == 'F' && hdr[3] == 'F'
                    && hdr[8] == 'W' && hdr[9] == 'A' && hdr[10] == 'V' && hdr[11] == 'E';

                if (!isRiffWave)
                {
                    if (audioWarnLogged == 0)
                    {
                        audioWarnLogged = 1;
                        Say(clipName + ".wav is compressed (not PCM WAV) - convert to WAV");
                    }
                    return;
                }

                bool played = false;
                string errMsg = null;

                // Try winmm PlaySound first
                try
                {
                    played = PlaySound(foundWav, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
                    if (!played) errMsg = "PlaySound returned false";
                }
                catch (Exception ex)
                {
                    errMsg = ex.GetType().Name + ": " + ex.Message;
                }

                // Fallback: MCI
                if (!played)
                {
                    try
                    {
                        mciSendString("close patrol_dispatch", null, 0, IntPtr.Zero);
                        string openCmd = "open \"" + foundWav + "\" type waveaudio alias patrol_dispatch";
                        int err = mciSendString(openCmd, null, 0, IntPtr.Zero);
                        if (err == 0)
                        {
                            err = mciSendString("play patrol_dispatch", null, 0, IntPtr.Zero);
                            if (err == 0) played = true;
                            else errMsg = "MCI play err " + err;
                        }
                        else
                        {
                            errMsg = "MCI open err " + err;
                        }
                    }
                    catch (Exception ex)
                    {
                        errMsg = ex.GetType().Name + ": " + ex.Message;
                    }
                }

                if (!played && audioWarnLogged == 0)
                {
                    audioWarnLogged = 1;
                    Say("Audio blocked on Black Port (" + errMsg + ")");
                }
            }
            catch (Exception ex)
            {
                if (audioWarnLogged == 0)
                {
                    audioWarnLogged = 1;
                    Say("Audio error: " + ex.Message);
                }
            }
        }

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
            try { PlaySound(null, IntPtr.Zero, 0); } catch { }
            try { mciSendString("close patrol_dispatch", null, 0, IntPtr.Zero); } catch { }

            foreach (Unit u in units)
            {
                if (u.Officer != null && u.Officer.Exists()) u.Officer.Delete();
                if (u.Car != null && u.Car.Exists()) u.Car.Delete();
            }
            units.Clear();
            ApplyCopStatus(false);
        }

        static void Say(string text)
        {
            GTA.UI.Screen.ShowSubtitle(text, 4000);
        }
    }
}
