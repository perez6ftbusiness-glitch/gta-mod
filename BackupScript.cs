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
            public Vector3 ParkSpot;
            public float ParkHeading;
            public Vector3 Post;
            public int StateStart;
            public bool Guarding;
            public bool WanderSet;
            public bool Warped;
            public int Slot;
        }

        class LicenseData
        {
            public string Name;
            public string Dob;
            public string Exp;
            public string Plate;
            public bool Wanted;
        }

        const int MaxUnits = 4;
        const int EnRouteTimeoutMs = 90000;
        const int ExitCarTimeoutMs = 6500;
        const int EnterCarWarpMs = 10000;
        const int LeaveTimeoutMs = 40000;

        static readonly Vector3 StationPos = new Vector3(441.0f, -982.0f, 30.68f);
        const float StationClockInRadius = 22f;

        readonly ObjectPool pool = new ObjectPool();
        readonly NativeMenu menu = new NativeMenu("PATROL", "Duty, Backup & Stops");
        readonly List<Unit> units = new List<Unit>();
        readonly Dictionary<int, LicenseData> licenseCache = new Dictionary<int, LicenseData>();
        readonly Random rng = new Random();

        Blip stationBlip;

        public bool IsOnDuty;
        public string Callsign = "SAM-44";
        public string Rank = "Officer";
        public int Xp = 0;
        public int Cash = 0;
        public int Bank = 929;
        public int TrafficStopsDone = 0;
        public int TrafficStopGoal = 3;
        public string OfficerStatus = "10-42 Off Duty";
        public string DispatchMessage = "";
        public int DispatchMessageUntil = 0;
        public DateTime ShiftStartUtc = DateTime.UtcNow;

        // Traffic stop state
        Vehicle activeVehicle;
        Vehicle stopVehicle;
        Vector3 stopTarget;
        bool stopInProgress;
        bool stopCompleted;
        int stopStartTime;
        string currentPlate = "28VHJ737";

        // Suspect / ID / Arrest state
        Ped activePed;
        bool pendingExitForId;
        Ped pendingSuspect;
        Vehicle pendingVehicle;
        int pendingExitStart;

        // License card overlay
        bool showLicenseCard;
        LicenseData shownLicense;
        int licenseCardUntil;
        int friskResultUntil;
        string friskResultText = "";

        // Horn hold state
        int hornHoldStart;
        int hornCooldownUntil;

        string savePath;

        public BackupScript()
        {
            string baseDir = AppContext.BaseDirectory;
            if (string.IsNullOrEmpty(baseDir)) baseDir = ".";
            savePath = Path.Combine(baseDir, "PatrolDuty.txt");

            LoadDuty();

            var clockIn = new NativeItem("Clock In (" + Callsign + ")", "Must be at Mission Row PD to clock in.");
            var clockOut = new NativeItem("Clock Out", "End shift and go off duty (civilian).");
            var trafficStop = new NativeItem("Traffic Stop (Nearest Vehicle)", "Also triggered by holding Horn in a car.");
            var askId = new NativeItem("Ask ID (Suspect)", "Suspect exits vehicle and presents license.");
            var frisk = new NativeItem("Frisk Subject", "Frisk suspect for weapons/contraband.");
            var cuff = new NativeItem("Cuff / Arrest Subject", "Detain subject (+XP / Cash).");
            var release = new NativeItem("Release Subject", "Release suspect and clear scene.");
            var code2 = new NativeItem("Request backup - Code 2", "Calm response, no siren.");
            var code3 = new NativeItem("Request backup - Code 3", "Lights & siren response.");
            var follow = new NativeItem("Officers follow me", "Walk behind you in formation.");
            var hold = new NativeItem("Officers hold here", "Hold current position.");
            var cancel = new NativeItem("Cancel backup", "All units return to patrol.");

            clockIn.Activated += (s, e) => { menu.Visible = false; ClockIn(); };
            clockOut.Activated += (s, e) => { menu.Visible = false; ClockOut(); };
            trafficStop.Activated += (s, e) => { menu.Visible = false; DoTrafficStop(); };
            askId.Activated += (s, e) => { menu.Visible = false; DoAskId(); };
            frisk.Activated += (s, e) => { menu.Visible = false; DoFrisk(); };
            cuff.Activated += (s, e) => { menu.Visible = false; DoCuff(); };
            release.Activated += (s, e) => { menu.Visible = false; DoRelease(); };
            code2.Activated += (s, e) => { menu.Visible = false; Request(false); };
            code3.Activated += (s, e) => { menu.Visible = false; Request(true); };
            follow.Activated += (s, e) => { menu.Visible = false; SetFollow(true); };
            hold.Activated += (s, e) => { menu.Visible = false; SetFollow(false); };
            cancel.Activated += (s, e) => { menu.Visible = false; DismissAll(); };

            menu.Add(clockIn);
            menu.Add(clockOut);
            menu.Add(trafficStop);
            menu.Add(askId);
            menu.Add(frisk);
            menu.Add(cuff);
            menu.Add(release);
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
                EnsureStationBlip(true);
                Say("PatrolBackup loaded - go to Mission Row PD to clock in (F10)");
            }
        }

        // ---------- save/load ----------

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

        // ---------- station / duty ----------

        void EnsureStationBlip(bool show)
        {
            try
            {
                if (show)
                {
                    if (stationBlip == null || !stationBlip.Exists())
                    {
                        stationBlip = World.CreateBlip(StationPos);
                        stationBlip.Name = "Clock In - Mission Row PD";
                        stationBlip.Color = BlipColor.Yellow;
                        stationBlip.IsShortRange = false;
                    }
                }
                else
                {
                    if (stationBlip != null && stationBlip.Exists())
                        stationBlip.Delete();
                    stationBlip = null;
                }
            }
            catch { }
        }

        bool IsAtStation()
        {
            try
            {
                Ped player = Game.Player.Character;
                if (player == null || !player.Exists()) return false;
                return player.Position.DistanceTo(StationPos) <= StationClockInRadius;
            }
            catch { return false; }
        }

        void ClockIn()
        {
            if (IsOnDuty)
            {
                OfficerStatus = "In Service";
                PlayRadioBeeps();
                PushDispatch("Dispatch: " + Callsign + ", you are already 10-8.", 3500);
                return;
            }

            if (!IsAtStation())
            {
                PlayRadioBeeps();
                EnsureStationBlip(true);
                PushDispatch("Dispatch: Go to Mission Row Police Station to clock in.", 4500);
                Say("Go to Mission Row Police Station to clock in.");
                return;
            }

            IsOnDuty = true;
            ShiftStartUtc = DateTime.UtcNow;
            OfficerStatus = "In Service";
            SaveDuty();

            EnsureStationBlip(false);
            ApplyCopStatus(true);
            GiveDutyGear();

            PlayRadioBeeps();
            PushDispatch("Dispatch: " + Callsign + ", show me 10-41. You are now In Service.", 4500);
        }

        void ClockOut()
        {
            if (!IsOnDuty)
            {
                PlayRadioBeeps();
                PushDispatch("Dispatch: " + Callsign + ", you are already 10-42.", 3500);
                return;
            }

            IsOnDuty = false;
            OfficerStatus = "10-42 Off Duty";
            SaveDuty();

            ApplyCopStatus(false);
            if (units.Count > 0) DismissAllInternal();
            ClearSceneState();

            EnsureStationBlip(true);
            PlayRadioBeeps();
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
            catch { }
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

        bool IsHornHeld()
        {
            try
            {
                // INPUT_VEH_HORN = 86
                if (Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, 86)) return true;
                if (Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 2, 86)) return true;
            }
            catch { }
            return false;
        }

        // ---------- backup ----------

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

            float along = ((slot % 2 == 0) ? 1f : -1f) * (1.5f + (slot / 2) * 4.0f);
            float curbSide = (slot % 2 == 0) ? 2.4f : -2.4f;

            Vector3 spot = roadNode + forward * along + right * curbSide;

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
                PushDispatch("Dispatch: You are off duty. Clock in at Mission Row PD first.", 3500);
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
                PushDispatch("Dispatch: No suitable parking spot found.", 3000);
                return;
            }

            Vector3 spawn = World.GetNextPositionOnStreet(scene.Around(110f + slot * 20f));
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
            Function.Call(Hash.SET_PED_KEEP_TASK, cop.Handle, true);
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

            Vector3 post = ComputePostAroundPlayer(slot);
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
            PlayRadioBeeps();
            PushDispatch(code3
                ? "Dispatch: Code 3 backup en route to your location."
                : "Dispatch: Code 2 backup en route to your location.", 4000);
        }

        Vector3 ComputePostAroundPlayer(int slot)
        {
            Ped player = Game.Player.Character;
            Vector3 center = (player != null && player.Exists()) ? player.Position : Vector3.Zero;

            double angle = slot * (Math.PI / 2.0) + Math.PI / 4.0;
            float radius = 2.6f;

            Vector3 post = center + new Vector3(
                (float)Math.Cos(angle) * radius,
                (float)Math.Sin(angle) * radius,
                0f);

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
                    float side = (i % 2 == 0) ? -1.5f : 1.5f;
                    float back = -2.0f - (i * 1.2f);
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

        // ---------- traffic stop (smooth, no jitter) ----------

        Vehicle FindNearestVehicleAhead()
        {
            try
            {
                Ped player = Game.Player.Character;
                if (player == null || !player.Exists()) return null;

                Vector3 refPos = player.Position;
                Vector3 refFwd = player.IsInVehicle() ? player.CurrentVehicle.ForwardVector : player.ForwardVector;

                Vehicle[] vehs = World.GetNearbyVehicles(refPos, 42f);
                Vehicle best = null;
                float bestScore = float.MaxValue;

                foreach (Vehicle v in vehs)
                {
                    if (v == null || !v.Exists()) continue;
                    if (v == player.CurrentVehicle) continue;
                    if (v == activeVehicle && stopCompleted) continue;

                    bool isBackupCar = false;
                    foreach (Unit u in units)
                    {
                        if (u.Car == v) { isBackupCar = true; break; }
                    }
                    if (isBackupCar) continue;

                    Ped driver = v.Driver;
                    if (driver == null || !driver.Exists() || driver.IsPlayer) continue;

                    Vector3 toVeh = v.Position - refPos;
                    float dist = toVeh.Length();
                    if (dist < 2f || dist > 42f) continue;

                    float dot = Vector3.Dot(Vector3.Normalize(toVeh), refFwd);
                    if (dot < 0.15f) continue; // prefer cars in front

                    float score = dist * (1.6f - dot);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = v;
                    }
                }
                return best;
            }
            catch { return null; }
        }

        void DoTrafficStop()
        {
            if (!IsOnDuty)
            {
                Say("Clock in first.");
                return;
            }

            if (stopInProgress)
            {
                Say("Traffic stop already in progress.");
                return;
            }

            Vehicle v = FindNearestVehicleAhead();
            if (v == null)
            {
                Say("No vehicle ahead to stop.");
                return;
            }

            Ped driver = v.Driver;
            if (driver == null || !driver.Exists()) return;

            activeVehicle = v;
            stopVehicle = v;
            activePed = driver;

            string plate = v.Mods.LicensePlate;
            if (string.IsNullOrEmpty(plate)) plate = "SA" + rng.Next(10000, 99999);
            currentPlate = plate;

            v.IsPersistent = true;
            driver.IsPersistent = true;
            driver.BlockPermanentEvents = true;
            Function.Call(Hash.CLEAR_PED_TASKS, driver.Handle);

            // Smooth shoulder pull-over target (stay on asphalt shoulder, avoid curb jitter)
            Vector3 right = v.RightVector;
            Vector3 fwd = v.ForwardVector;
            Vector3 target = v.Position + right * 3.1f + fwd * 8.5f;

            World.GetGroundHeight(target, out float gh);
            if (gh > 0f) target.Z = gh;

            stopTarget = target;
            stopInProgress = true;
            stopCompleted = false;
            stopStartTime = Game.GameTime;

            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE,
                driver.Handle, v.Handle,
                target.X, target.Y, target.Z,
                9f, 786603, 3.5f);

            OfficerStatus = "Traffic Stop";
            PlayRadioBeeps();
            PushDispatch("Dispatch: " + Callsign + ", attempting traffic stop. Plate " + currentPlate + ".", 4000);
        }

        void FinishTrafficStop(Vehicle v)
        {
            if (v == null || !v.Exists()) return;

            // Kill speed, engine off, freeze so car never rolls or jitters
            Function.Call(Hash.SET_VEHICLE_FORWARD_SPEED, v.Handle, 0f);
            v.Speed = 0f;
            Function.Call(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, v.Handle);
            Function.Call(Hash.SET_VEHICLE_ENGINE_ON, v.Handle, false, true, false);
            v.IsPositionFrozen = true;

            stopInProgress = false;
            stopCompleted = true;

            Ped driver = v.Driver;
            if (driver != null && driver.Exists())
            {
                activePed = driver;
                driver.BlockPermanentEvents = true;
                driver.IsPersistent = true;
            }

            TrafficStopsDone++;
            Xp += 25;
            Cash += 150;
            OfficerStatus = "On Location";
            SaveDuty();

            PlayRadioBeeps();
            PushDispatch("Dispatch: " + Callsign + " on location. Plate " + currentPlate + ".", 5000);
        }

        // ---------- suspect exit + ID + frisk + arrest ----------

        Ped FindNearestPed()
        {
            try
            {
                Ped player = Game.Player.Character;
                if (player == null || !player.Exists()) return null;

                if (activePed != null && activePed.Exists() && !activePed.IsDead
                    && activePed.Position.DistanceTo(player.Position) < 18f)
                    return activePed;

                if (activeVehicle != null && activeVehicle.Exists())
                {
                    Ped d = activeVehicle.Driver;
                    if (d != null && d.Exists() && !d.IsDead && d != player)
                        return d;
                }

                Ped[] peds = World.GetNearbyPeds(player.Position, 9f);
                Ped best = null;
                float bestDist = float.MaxValue;

                foreach (Ped p in peds)
                {
                    if (p == null || !p.Exists() || p.IsDead || p == player) continue;

                    bool isBackup = false;
                    foreach (Unit u in units)
                    {
                        if (u.Officer == p) { isBackup = true; break; }
                    }
                    if (isBackup) continue;

                    float d = p.Position.DistanceTo(player.Position);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = p;
                    }
                }
                return best;
            }
            catch { return null; }
        }

        LicenseData GetOrCreateLicense(Ped p)
        {
            if (p == null || !p.Exists()) return null;

            LicenseData lic;
            if (licenseCache.TryGetValue(p.Handle, out lic))
            {
                lic.Plate = currentPlate;
                return lic;
            }

            string[] first = { "Johnny", "Marcus", "Tina", "Sarah", "David", "Elena", "Trevor", "Aria", "Kevin", "Monica" };
            string[] last = { "Carter", "Venito", "Miller", "Reyes", "Brooks", "Stone", "Hale", "Vance", "Lopez", "Foster" };

            int y1 = 1988 + rng.Next(0, 20);
            int m1 = 1 + rng.Next(0, 12);
            int d1 = 1 + rng.Next(0, 28);

            int y2 = 2026 + rng.Next(0, 4);
            int m2 = 1 + rng.Next(0, 12);
            int d2 = 1 + rng.Next(0, 28);

            lic = new LicenseData
            {
                Name = first[rng.Next(first.Length)] + " " + last[rng.Next(last.Length)],
                Dob = y1.ToString("0000") + "-" + m1.ToString("00") + "-" + d1.ToString("00"),
                Exp = y2.ToString("0000") + "-" + m2.ToString("00") + "-" + d2.ToString("00"),
                Plate = currentPlate,
                Wanted = rng.Next(0, 100) < 25
            };

            licenseCache[p.Handle] = lic;
            return lic;
        }

        void BeginSuspectExit(Ped suspect, bool forIdCheck)
        {
            if (suspect == null || !suspect.Exists()) return;

            activePed = suspect;
            suspect.IsPersistent = true;
            suspect.BlockPermanentEvents = true;

            if (suspect.IsInVehicle())
            {
                Vehicle veh = suspect.CurrentVehicle;
                if (veh != null && veh.Exists())
                {
                    veh.IsPositionFrozen = false;
                    Function.Call(Hash.SET_VEHICLE_FORWARD_SPEED, veh.Handle, 0f);
                    veh.Speed = 0f;
                    Function.Call(Hash.SET_VEHICLE_DOOR_OPEN, veh.Handle, 0, false, true);
                }

                Function.Call(Hash.CLEAR_PED_TASKS, suspect.Handle);
                Function.Call(Hash.TASK_LEAVE_VEHICLE, suspect.Handle, veh.Handle, 0);

                pendingExitForId = forIdCheck;
                pendingSuspect = suspect;
                pendingVehicle = veh;
                pendingExitStart = Game.GameTime;
            }
            else
            {
                if (forIdCheck) PositionSuspectForId(suspect);
            }
        }

        void PositionSuspectForId(Ped suspect)
        {
            if (suspect == null || !suspect.Exists()) return;

            Ped player = Game.Player.Character;
            Vector3 right = player.RightVector;
            Vector3 fwd = player.ForwardVector;
            Vector3 spot = player.Position + fwd * 1.7f + right * 0.55f;
            World.GetGroundHeight(spot, out float gh);
            if (gh > 0f) spot.Z = gh;

            Function.Call(Hash.CLEAR_PED_TASKS, suspect.Handle);
            Function.Call(Hash.TASK_GO_TO_ENTITY, suspect.Handle, player.Handle, -1, 1.7f, 1.5f, 1073741824, 0);
            Function.Call(Hash.TASK_TURN_PED_TO_FACE_ENTITY, suspect.Handle, player.Handle, 2500);

            LicenseData lic = GetOrCreateLicense(suspect);
            shownLicense = lic;
            showLicenseCard = true;
            licenseCardUntil = Game.GameTime + 12000;

            PlayRadioBeeps();
            PushDispatch("Dispatch: " + Callsign + ", 10-29 ID check: " + lic.Name + " | Plate " + lic.Plate + ".", 4500);
        }

        void DoAskId()
        {
            if (!IsOnDuty) { Say("Clock in first."); return; }

            Ped p = FindNearestPed();
            if (p == null) { Say("No suspect nearby."); return; }

            BeginSuspectExit(p, true);
        }

        void DoFrisk()
        {
            if (!IsOnDuty) { Say("Clock in first."); return; }

            Ped p = FindNearestPed();
            if (p == null) { Say("No suspect nearby."); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;

            if (p.IsInVehicle())
            {
                BeginSuspectExit(p, false);
                // Force immediate exit next to car so frisk works right away
                Vehicle veh = p.CurrentVehicle;
                if (veh != null && veh.Exists())
                {
                    Vector3 exitPos = veh.Position + veh.RightVector * 1.8f - veh.ForwardVector * 0.4f;
                    World.GetGroundHeight(exitPos, out float gh);
                    if (gh > 0f) exitPos.Z = gh;
                    Function.Call(Hash.SET_PED_INTO_VEHICLE, p.Handle, 0, -2);
                    p.Position = exitPos;
                    veh.IsPositionFrozen = true;
                }
            }

            Function.Call(Hash.CLEAR_PED_TASKS, p.Handle);
            Function.Call(Hash.TASK_HANDS_UP, p.Handle, 15000, 0, true);

            LicenseData lic = GetOrCreateLicense(p);
            if (lic.Wanted)
            {
                friskResultText = "FRISK COMPLETE: FOUND KNIFE / CONTRABAND";
                friskResultUntil = Game.GameTime + 5500;
                p.Weapons.Give(WeaponHash.Knife, 1, true, true);
            }
            else
            {
                friskResultText = "FRISK COMPLETE: No weapons found.";
                friskResultUntil = Game.GameTime + 5500;
            }

            PlayRadioBeeps();
            PushDispatch("Dispatch: " + Callsign + " frisking subject.", 3500);
        }

        void DoCuff()
        {
            if (!IsOnDuty) { Say("Clock in first."); return; }

            Ped p = FindNearestPed();
            if (p == null) { Say("No suspect nearby."); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;

            // Ensure suspect is on foot first
            if (p.IsInVehicle())
            {
                Vehicle veh = p.CurrentVehicle;
                if (veh != null && veh.Exists())
                {
                    Vector3 exitPos = veh.Position + veh.RightVector * 1.8f - veh.ForwardVector * 0.4f;
                    World.GetGroundHeight(exitPos, out float gh);
                    if (gh > 0f) exitPos.Z = gh;
                    Function.Call(Hash.SET_PED_INTO_VEHICLE, p.Handle, 0, -2);
                    p.Position = exitPos;
                    veh.IsPositionFrozen = true;
                }
            }

            Ped player = Game.Player.Character;
            Function.Call(Hash.CLEAR_PED_TASKS, p.Handle);
            Function.Call(Hash.SET_ENABLE_HANDCUFFS, p.Handle, true);
            Function.Call(Hash.TASK_ARREST_PED, player.Handle, p.Handle);

            Xp += 40;
            Cash += 350;
            OfficerStatus = "Suspect in Custody";
            SaveDuty();

            PlayRadioBeeps();
            PushDispatch("Dispatch: Subject cuffed / detained. +40 XP, +$350.", 4500);
        }

        void DoRelease()
        {
            if (activePed != null && activePed.Exists())
            {
                Function.Call(Hash.SET_ENABLE_HANDCUFFS, activePed.Handle, false);
                Function.Call(Hash.CLEAR_PED_TASKS, activePed.Handle);
                activePed.BlockPermanentEvents = false;
                Function.Call(Hash.SET_PED_KEEP_TASK, activePed.Handle, false);
                activePed.MarkAsNoLongerNeeded();
            }

            if (activeVehicle != null && activeVehicle.Exists())
            {
                activeVehicle.IsPositionFrozen = false;
                Function.Call(Hash.SET_VEHICLE_ENGINE_ON, activeVehicle.Handle, true, true, false);
                activeVehicle.MarkAsNoLongerNeeded();
            }

            ClearSceneState();
            Say("Subject released.");
        }

        void ClearSceneState()
        {
            activePed = null;
            activeVehicle = null;
            stopVehicle = null;
            stopInProgress = false;
            stopCompleted = false;
            pendingExitForId = false;
            pendingSuspect = null;
            pendingVehicle = null;
            showLicenseCard = false;
            friskResultUntil = 0;
        }

        // ---------- tick ----------

        void OnTick(object sender, EventArgs e)
        {
            pool.Process();

            if (IsOnDuty)
            {
                EnsureStationBlip(false);
                if (Function.Call<int>(Hash.GET_PLAYER_WANTED_LEVEL, Game.Player.Handle) > 0)
                    Function.Call(Hash.SET_PLAYER_WANTED_LEVEL, Game.Player.Handle, 0, false);

                // Hold horn while in a vehicle to trigger traffic stop
                Ped player = Game.Player.Character;
                if (player != null && player.Exists() && player.IsInVehicle() && !stopInProgress)
                {
                    if (IsHornHeld())
                    {
                        if (hornHoldStart == 0) hornHoldStart = Game.GameTime;
                        else if (Game.GameTime - hornHoldStart > 450 && Game.GameTime >= hornCooldownUntil)
                        {
                            hornCooldownUntil = Game.GameTime + 4500;
                            DoTrafficStop();
                        }
                    }
                    else
                    {
                        hornHoldStart = 0;
                    }
                }
                else
                {
                    hornHoldStart = 0;
                }
            }
            else
            {
                EnsureStationBlip(true);
                DrawStationMarkerAndHint();
            }

            UpdateTrafficStopState();
            UpdatePendingExitState();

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
            DrawShiftHud();
            DrawInteractionOverlays();
        }

        void UpdateTrafficStopState()
        {
            if (!stopInProgress || stopVehicle == null || !stopVehicle.Exists())
                return;

            float dist = stopVehicle.Position.DistanceTo(stopTarget);
            float speed = stopVehicle.Speed;
            int elapsed = Game.GameTime - stopStartTime;

            if (dist < 5.5f || speed < 1.8f || elapsed > 5500)
            {
                FinishTrafficStop(stopVehicle);
            }
        }

        void UpdatePendingExitState()
        {
            if (!pendingExitForId || pendingSuspect == null || !pendingSuspect.Exists())
                return;

            bool exited = !pendingSuspect.IsInVehicle();
            int elapsed = Game.GameTime - pendingExitStart;

            if (exited || elapsed > 1400)
            {
                if (!exited && pendingVehicle != null && pendingVehicle.Exists())
                {
                    Vector3 exitPos = pendingVehicle.Position + pendingVehicle.RightVector * 1.8f - pendingVehicle.ForwardVector * 0.4f;
                    World.GetGroundHeight(exitPos, out float gh);
                    if (gh > 0f) exitPos.Z = gh;

                    Function.Call(Hash.SET_PED_INTO_VEHICLE, pendingSuspect.Handle, 0, -2);
                    pendingSuspect.Position = exitPos;
                    pendingVehicle.IsPositionFrozen = true;
                }

                pendingExitForId = false;
                PositionSuspectForId(pendingSuspect);
            }
        }

        void DrawStationMarkerAndHint()
        {
            try
            {
                Ped player = Game.Player.Character;
                if (player == null || !player.Exists()) return;

                float dist = player.Position.DistanceTo(StationPos);
                if (dist < 150f)
                {
                    Function.Call(Hash.DRAW_MARKER,
                        1,
                        StationPos.X, StationPos.Y, StationPos.Z - 0.95f,
                        0f, 0f, 0f,
                        0f, 0f, 0f,
                        1.4f, 1.4f, 1.1f,
                        30, 115, 230, 150,
                        false, false, 2, false, null, null, false);
                }

                if (dist <= StationClockInRadius)
                {
                    DrawRect(0.5f, 0.89f, 0.34f, 0.045f, 10, 16, 28, 205);
                    DrawTextCentered("MISSION ROW PD - Tap F10 -> Clock In", 0.5f, 0.878f, 0.32f, 255, 215, 90, 255);
                }
            }
            catch { }
        }

        bool Update(Unit u)
        {
            int now = Game.GameTime;

            switch (u.State)
            {
                case UnitState.EnRoute:
                    float dist = u.Car.Position.DistanceTo(u.ParkSpot);
                    if (dist < 18f && u.Car.Speed < 3.0f)
                    {
                        u.Car.IsSirenActive = false;
                        Function.Call(Hash.SET_VEHICLE_ENGINE_ON, u.Car.Handle, false, true, false);
                        Function.Call(Hash.TASK_LEAVE_VEHICLE, u.Officer.Handle, u.Car.Handle, 0);
                        u.State = UnitState.Arrived;
                        u.StateStart = now;
                    }
                    else if (now - u.StateStart > EnRouteTimeoutMs)
                    {
                        Ped player = Game.Player.Character;
                        Vector3 safe = World.GetNextPositionOnSidewalk(player.Position.Around(8f));
                        if (safe == Vector3.Zero) safe = player.Position.Around(4f);
                        u.Officer.Position = safe;
                        u.Post = ComputePostAroundPlayer(u.Slot);
                        u.Officer.Task.GoTo(u.Post);
                        u.State = UnitState.OnScene;
                        u.StateStart = now;
                    }
                    break;

                case UnitState.Arrived:
                    if (!u.Officer.IsInVehicle())
                    {
                        u.Post = ComputePostAroundPlayer(u.Slot);
                        u.Officer.Task.GoTo(u.Post);
                        u.State = UnitState.OnScene;
                        u.StateStart = now;
                    }
                    else if (now - u.StateStart > ExitCarTimeoutMs)
                    {
                        Function.Call(Hash.CLEAR_PED_TASKS, u.Officer.Handle);
                        u.Post = ComputePostAroundPlayer(u.Slot);
                        u.Officer.Position = u.Post;
                        u.Officer.Task.GuardCurrentPosition();
                        u.State = UnitState.OnScene;
                        u.StateStart = now;
                        u.Guarding = true;
                    }
                    break;

                case UnitState.OnScene:
                    if (!u.Guarding && u.Officer.Position.DistanceTo(u.Post) < 2.2f)
                    {
                        u.Officer.Task.GuardCurrentPosition();
                        u.Guarding = true;
                    }
                    else if (!u.Guarding && now - u.StateStart > 10000)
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

        // ---------- HUD drawing (fixed wrap!) ----------

        void PushDispatch(string msg, int durationMs)
        {
            DispatchMessage = msg;
            DispatchMessageUntil = Game.GameTime + durationMs;
        }

        void DrawDispatchHud()
        {
            if (!IsOnDuty) return;

            try
            {
                float x = 0.018f;
                float y = 0.60f;
                float w = 0.25f;
                float h = 0.175f;

                DrawRect(x + w / 2f + 0.003f, y + h / 2f + 0.004f, w, h, 0, 0, 0, 110);
                DrawRect(x + w / 2f, y + h / 2f, w, h, 45, 72, 115, 220);
                DrawRect(x + w / 2f, y + h / 2f, w - 0.005f, h - 0.007f, 11, 16, 26, 225);
                DrawRect(x + w / 2f, y + 0.012f, w - 0.008f, 0.010f, 90, 130, 190, 45);

                DrawRect(x + 0.005f, y + h / 2f, 0.005f, h - 0.008f, 25, 90, 200, 245);
                DrawRect(x + 0.009f, y + h / 2f, 0.0025f, h - 0.008f, 200, 35, 40, 235);

                // Shield crest
                float cx = x + 0.036f;
                float topY = y + 0.022f;
                float step = 0.0030f;

                float[] rimWidths = new float[]
                {
                    0.034f, 0.036f, 0.036f, 0.034f, 0.032f,
                    0.030f, 0.028f, 0.026f, 0.024f, 0.021f,
                    0.018f, 0.015f, 0.012f, 0.008f, 0.005f
                };

                for (int i = 0; i < rimWidths.Length; i++)
                {
                    float ry = topY + i * step;
                    DrawRect(cx, ry, rimWidths[i], step + 0.0004f, 205, 178, 110, 255);
                    float innerW = Math.Max(0.003f, rimWidths[i] - 0.005f);
                    DrawRect(cx, ry, innerW, step + 0.0002f, 14, 28, 62, 255);
                }

                DrawRect(cx, topY + 0.004f, 0.029f, 0.0045f, 190, 30, 35, 240);
                DrawRect(cx, topY + 0.0085f, 0.026f, 0.003f, 30, 95, 205, 240);

                DrawTextCentered("BLUELINE", cx, topY - 0.0035f, 0.18f, 255, 215, 120, 255);
                DrawTextCentered("911", cx, topY + 0.0135f, 0.40f, 255, 255, 255, 255);
                DrawTextCentered("DISPATCH", cx, topY + 0.034f, 0.17f, 215, 225, 240, 240);

                // Header
                float textX = x + 0.065f;
                DrawTextWrapped("DISPATCH", textX, y + 0.010f, 0.35f, 0.14f, 255, 255, 255, 255);
                DrawTextWrapped("BLUELINE CAD  •  Officer Status", textX, y + 0.032f, 0.23f, 0.15f, 165, 190, 225, 235);

                bool priority = OfficerStatus == "Priority Response" || OfficerStatus == "Traffic Stop";
                float pillX = x + w - 0.036f;
                float pillY = y + 0.024f;
                DrawRect(pillX, pillY, 0.058f, 0.022f,
                    priority ? 190 : 25,
                    priority ? 30 : 135,
                    priority ? 35 : 85,
                    235);
                DrawTextCentered(priority ? "CODE 3" : "ON DUTY", pillX, pillY - 0.010f, 0.22f, 255, 255, 255, 255);

                DrawRect(x + w / 2f, y + 0.052f, w - 0.018f, 0.002f, 60, 95, 145, 160);

                DrawTextWrapped("CALLSIGN: " + Callsign, x + 0.014f, y + 0.062f, 0.29f, 0.22f, 240, 245, 255, 255);

                DrawRect(x + 0.020f, y + 0.091f, 0.007f, 0.007f,
                    priority ? 255 : 60,
                    priority ? 60 : 215,
                    priority ? 60 : 105,
                    255);
                DrawTextWrapped("STATUS: " + OfficerStatus, x + 0.029f, y + 0.082f, 0.27f, 0.21f,
                    priority ? 255 : 175,
                    priority ? 85 : 235,
                    priority ? 85 : 195,
                    255);

                if (!string.IsNullOrEmpty(DispatchMessage) && Game.GameTime < DispatchMessageUntil)
                {
                    DrawRect(x + w / 2f, y + 0.134f, w - 0.020f, 0.044f, 18, 28, 46, 180);
                    DrawTextWrapped(DispatchMessage, x + 0.014f, y + 0.118f, 0.23f, 0.22f, 230, 240, 255, 255);
                }
            }
            catch { }
        }

        // ---------- Top-Right Career / Shift HUD ----------

        void DrawShiftHud()
        {
            if (!IsOnDuty) return;

            try
            {
                // Positioned lower than top-right FPS counter
                float rx = 0.845f;
                float ry = 0.055f;
                float rw = 0.142f;
                float rh = 0.105f;

                DrawRect(rx + rw / 2f, ry + rh / 2f, rw, rh, 12, 18, 28, 210);
                DrawRect(rx + 0.005f, ry + rh / 2f, 0.004f, rh - 0.006f, 45, 135, 235, 240);

                DrawTextWrapped("$" + Cash, rx + 0.012f, ry + 0.006f, 0.34f, 0.08f, 255, 255, 255, 255);
                DrawTextWrapped("Bank $" + Bank, rx + 0.072f, ry + 0.012f, 0.22f, 0.07f, 175, 205, 235, 245);

                DrawTextWrapped("★ " + Rank, rx + 0.012f, ry + 0.034f, 0.28f, 0.08f, 110, 190, 255, 255);
                DrawTextWrapped(DateTime.Now.ToString("HH:mm"), rx + 0.012f, ry + 0.058f, 0.26f, 0.08f, 220, 230, 240, 245);

                // ON DUTY green pill
                DrawRect(rx + rw - 0.030f, ry + 0.084f, 0.056f, 0.022f, 25, 145, 85, 235);
                DrawTextCentered("ON DUTY", rx + rw - 0.030f, ry + 0.074f, 0.20f, 255, 255, 255, 255);

                // Shift objective box
                float ox = 0.650f;
                float oy = 0.055f;
                float ow = 0.185f;
                float oh = 0.042f;

                bool objDone = TrafficStopsDone >= TrafficStopGoal;
                DrawRect(ox + ow / 2f, oy + oh / 2f, ow, oh, 12, 18, 28, 205);
                DrawRect(ox + 0.003f, oy + oh / 2f, 0.003f, oh - 0.006f,
                    objDone ? 60 : 230, objDone ? 200 : 175, objDone ? 100 : 60, 235);
                DrawTextWrapped("SHIFT OBJECTIVE", ox + 0.008f, oy + 0.004f, 0.20f, 0.17f, 165, 195, 230, 240);
                DrawTextWrapped("Perform " + TrafficStopGoal + " traffic stops  " + Math.Min(TrafficStopsDone, TrafficStopGoal) + "/" + TrafficStopGoal,
                    ox + 0.008f, oy + 0.020f, 0.23f, 0.17f, objDone ? 110 : 255, objDone ? 230 : 235, objDone ? 130 : 160, 255);
            }
            catch { }
        }

        // ---------- Driver License Card + Frisk banner ----------

        void DrawInteractionOverlays()
        {
            try
            {
                if (showLicenseCard && shownLicense != null && Game.GameTime < licenseCardUntil)
                {
                    // Placed on left side above CAD box (clear of touch buttons)
                    float w = 0.275f;
                    float h = 0.140f;
                    float x = 0.018f;
                    float y = 0.385f;

                    // Shadow + white card body
                    DrawRect(x + w / 2f + 0.003f, y + h / 2f + 0.003f, w, h, 0, 0, 0, 120);
                    DrawRect(x + w / 2f, y + h / 2f, w, h, 240, 244, 248, 250);

                    // Header blue band + red accent
                    DrawRect(x + w / 2f, y + 0.016f, w, 0.028f, 24, 68, 142, 250);
                    DrawRect(x + w / 2f, y + 0.032f, w, 0.004f, 195, 35, 40, 240);

                    DrawTextWrapped("SAN ANDREAS", x + 0.010f, y + 0.004f, 0.32f, 0.15f, 255, 255, 255, 255);
                    DrawTextWrapped("DRIVER LICENSE", x + 0.125f, y + 0.008f, 0.22f, 0.15f, 215, 232, 255, 250);

                    // Photo box with silhouette
                    DrawRect(x + 0.036f, y + 0.080f, 0.048f, 0.070f, 165, 178, 192, 255);
                    DrawRect(x + 0.036f, y + 0.066f, 0.020f, 0.020f, 90, 105, 125, 255); // head
                    DrawRect(x + 0.036f, y + 0.090f, 0.036f, 0.026f, 90, 105, 125, 255); // shoulders

                    // Text fields (dark navy, properly wrapped)
                    float fx = x + 0.066f;
                    DrawTextWrapped("NAME: " + shownLicense.Name, fx, y + 0.036f, 0.23f, 0.20f, 15, 25, 40, 255);
                    DrawTextWrapped("DOB: " + shownLicense.Dob, fx, y + 0.056f, 0.22f, 0.20f, 15, 25, 40, 255);
                    DrawTextWrapped("EXP: " + shownLicense.Exp, fx, y + 0.076f, 0.22f, 0.20f, 15, 25, 40, 255);
                    DrawTextWrapped("PLATE: " + shownLicense.Plate, fx, y + 0.096f, 0.22f, 0.20f, 15, 25, 40, 255);

                    if (shownLicense.Wanted)
                        DrawTextWrapped("FLAG: SUSPENDED / WANTED", fx, y + 0.114f, 0.21f, 0.20f, 195, 30, 35, 255);
                    else
                        DrawTextWrapped("STATUS: VALID", fx, y + 0.114f, 0.21f, 0.20f, 25, 125, 60, 255);
                }

                if (friskResultUntil > 0 && Game.GameTime < friskResultUntil)
                {
                    DrawRect(0.5f, 0.82f, 0.36f, 0.040f, 15, 22, 34, 225);
                    DrawTextCentered(friskResultText, 0.5f, 0.808f, 0.28f, 255, 225, 140, 255);
                }
            }
            catch { }
        }

        static void DrawRect(float x, float y, float w, float h, int r, int g, int b, int a)
        {
            Function.Call(Hash.DRAW_RECT, x, y, w, h, r, g, b, a);
        }

        static void DrawTextWrapped(string text, float x, float y, float scale, float maxWidth, int r, int g, int b, int a)
        {
            Function.Call(Hash.SET_TEXT_FONT, 0);
            Function.Call(Hash.SET_TEXT_SCALE, scale, scale);
            Function.Call(Hash.SET_TEXT_COLOUR, r, g, b, a);
            Function.Call(Hash.SET_TEXT_OUTLINE);
            Function.Call(Hash.SET_TEXT_DROP_SHADOW);
            Function.Call(Hash.SET_TEXT_WRAP, x, x + maxWidth);
            Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text);
            Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, x, y, 0);
        }

        static void DrawTextCentered(string text, float x, float y, float scale, int r, int g, int b, int a)
        {
            Function.Call(Hash.SET_TEXT_FONT, 0);
            Function.Call(Hash.SET_TEXT_SCALE, scale, scale);
            Function.Call(Hash.SET_TEXT_COLOUR, r, g, b, a);
            Function.Call(Hash.SET_TEXT_OUTLINE);
            Function.Call(Hash.SET_TEXT_DROP_SHADOW);
            Function.Call(Hash.SET_TEXT_WRAP, 0.0f, 1.0f);
            Function.Call(Hash.SET_TEXT_CENTRE, true);
            Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text);
            Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, x, y, 0);
            Function.Call(Hash.SET_TEXT_CENTRE, false);
        }

        // ---------- in-game audio (restored working beep) ----------

        void PlayRadioBeeps()
        {
            try
            {
                Function.Call(Hash.PLAY_SOUND, -1, "Beep_Red", "DLC_HEIST_HACKING_SNAKE_SOUNDS", 1, 0, 1.0f);
                Function.Call(Hash.PLAY_SOUND, -1, "Beep_Green", "DLC_HEIST_HACKING_SNAKE_SOUNDS", 1, 0, 1.0f);
                Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "TIMER_STOP", "HUD_MINI_GAME_SOUNDSET", true);
            }
            catch { }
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
                Function.Call(Hash.SET_PED_KEEP_TASK, u.Officer.Handle, false);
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
            EnsureStationBlip(false);
            ClearSceneState();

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
