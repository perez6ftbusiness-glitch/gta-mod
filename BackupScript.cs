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
        enum DocCardType { None, License, Registration, Insurance }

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

        class SuspectProfile
        {
            public string Name;
            public string Dob;
            public string Exp;
            public string Plate;
            public string Vin;
            public string VehicleModel;
            public string InsuranceCompany;
            public string PolicyNumber;
            public bool Wanted;
            public int Archetype; // 0 Coop, 1 Nervous, 2 Aggressive, 3 Wanted
            // Portrait variation
            public int SkinR, SkinG, SkinB;
            public int HairR, HairG, HairB;
            public int ShirtR, ShirtG, ShirtB;
            public int HairStyle;
            public bool Glasses;
            public bool Beard;
        }

        const int MaxUnits = 4;
        const int EnRouteTimeoutMs = 90000;
        const int ExitCarTimeoutMs = 6500;
        const int EnterCarWarpMs = 10000;
        const int LeaveTimeoutMs = 40000;

        static readonly Vector3 StationPos = new Vector3(441.0f, -982.0f, 30.68f);
        const float StationClockInRadius = 22f;

        readonly ObjectPool pool = new ObjectPool();
        readonly NativeMenu menu = new NativeMenu("PATROL", "Duty, Stops & Backup");
        readonly List<Unit> units = new List<Unit>();
        readonly Dictionary<int, SuspectProfile> profileCache = new Dictionary<int, SuspectProfile>();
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

        // Suspect state
        Ped activePed;
        Ped cuffedPed;
        bool suspectOutActionPending; // used only for frisk/cuff exit
        int suspectOutActionType;     // 1 = frisk, 2 = cuff
        int suspectActionStart;
        int cuffAnimAppliedAt;

        // Overlays
        DocCardType activeCard = DocCardType.None;
        SuspectProfile shownProfile;
        int cardUntil;

        string questionResponse = "";
        int questionResponseUntil;
        string friskBanner = "";
        int friskBannerUntil;

        // Horn hold
        int hornHoldStart;
        int hornCooldownUntil;

        string savePath;

        public BackupScript()
        {
            string baseDir = AppContext.BaseDirectory;
            if (string.IsNullOrEmpty(baseDir)) baseDir = ".";
            savePath = Path.Combine(baseDir, "PatrolDuty.txt");

            LoadDuty();
            PreloadAnimDicts();

            var clockIn = new NativeItem("Clock In (" + Callsign + ")", "Must be at Mission Row PD to clock in.");
            var clockOut = new NativeItem("Clock Out", "End shift and go off duty (civilian).");
            var trafficStop = new NativeItem("Traffic Stop (Nearest Vehicle)", "Also triggered by holding Horn in a car.");

            var askLicense = new NativeItem("Ask Driver License", "Suspect stays in car and shows license.");
            var askReg = new NativeItem("Ask Vehicle Registration", "Suspect stays in car and shows registration.");
            var askIns = new NativeItem("Ask Proof of Insurance", "Suspect stays in car and shows insurance.");

            var qStop = new NativeItem("Q: Why did I stop you?", "Ask suspect in car.");
            var qHeading = new NativeItem("Q: Where are you heading?", "Ask suspect in car.");
            var qWeapons = new NativeItem("Q: Any weapons in car?", "Ask suspect in car.");
            var qDrink = new NativeItem("Q: Have you been drinking?", "Ask suspect in car.");

            var frisk = new NativeItem("Order Out & Frisk", "Suspect exits and pat-down animation plays.");
            var cuff = new NativeItem("Order Out & Cuff / Arrest", "Handcuff animation + detained.");
            var release = new NativeItem("Release Subject", "Release suspect and clear scene.");

            var code2 = new NativeItem("Request backup - Code 2", "Calm response, no siren.");
            var code3 = new NativeItem("Request backup - Code 3", "Lights & siren response.");
            var follow = new NativeItem("Officers follow me", "Walk behind you in formation.");
            var hold = new NativeItem("Officers hold here", "Hold current position.");
            var cancel = new NativeItem("Cancel backup", "All units return to patrol.");

            clockIn.Activated += (s, e) => { menu.Visible = false; ClockIn(); };
            clockOut.Activated += (s, e) => { menu.Visible = false; ClockOut(); };
            trafficStop.Activated += (s, e) => { menu.Visible = false; DoTrafficStop(); };

            askLicense.Activated += (s, e) => { menu.Visible = false; DoAskLicense(); };
            askReg.Activated += (s, e) => { menu.Visible = false; DoAskRegistration(); };
            askIns.Activated += (s, e) => { menu.Visible = false; DoAskInsurance(); };

            qStop.Activated += (s, e) => { menu.Visible = false; DoAskQuestion(0); };
            qHeading.Activated += (s, e) => { menu.Visible = false; DoAskQuestion(1); };
            qWeapons.Activated += (s, e) => { menu.Visible = false; DoAskQuestion(2); };
            qDrink.Activated += (s, e) => { menu.Visible = false; DoAskQuestion(3); };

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
            menu.Add(askLicense);
            menu.Add(askReg);
            menu.Add(askIns);
            menu.Add(qStop);
            menu.Add(qHeading);
            menu.Add(qWeapons);
            menu.Add(qDrink);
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

        void PreloadAnimDicts()
        {
            try
            {
                Function.Call(Hash.REQUEST_ANIM_DICT, "mp_arrest_paired");
                Function.Call(Hash.REQUEST_ANIM_DICT, "mp_arresting");
                Function.Call(Hash.REQUEST_ANIM_DICT, "random@arrests");
            }
            catch { }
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

        // ---------- traffic stop ----------

        Vehicle FindNearestVehicleAhead()
        {
            try
            {
                Ped player = Game.Player.Character;
                if (player == null || !player.Exists()) return null;

                Vector3 refPos = player.Position;
                Vector3 refFwd = player.IsInVehicle() ? player.CurrentVehicle.ForwardVector : player.ForwardVector;

                Vehicle[] vehs = World.GetNearbyVehicles(refPos, 45f);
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
                    if (dist < 2f || dist > 45f) continue;

                    float dot = Vector3.Dot(Vector3.Normalize(toVeh), refFwd);
                    if (dot < 0.1f) continue;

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
            cuffedPed = null;

            string plate = v.Mods.LicensePlate;
            if (string.IsNullOrEmpty(plate)) plate = "SA" + rng.Next(10000, 99999);
            currentPlate = plate;

            v.IsPersistent = true;
            driver.IsPersistent = true;
            driver.BlockPermanentEvents = true;
            Function.Call(Hash.CLEAR_PED_TASKS, driver.Handle);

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

        // ---------- suspect profile & docs ----------

        Ped FindNearestSuspect()
        {
            try
            {
                Ped player = Game.Player.Character;
                if (player == null || !player.Exists()) return null;

                if (activePed != null && activePed.Exists() && !activePed.IsDead
                    && activePed.Position.DistanceTo(player.Position) < 22f)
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

        SuspectProfile GetOrCreateProfile(Ped p)
        {
            if (p == null || !p.Exists()) return null;

            SuspectProfile prof;
            if (profileCache.TryGetValue(p.Handle, out prof))
            {
                prof.Plate = currentPlate;
                return prof;
            }

            string[] first = { "Johnny", "Marcus", "Tina", "Sarah", "David", "Elena", "Trevor", "Aria", "Kevin", "Monica", "Liam", "Chloe" };
            string[] last = { "Carter", "Venito", "Miller", "Reyes", "Brooks", "Stone", "Hale", "Vance", "Lopez", "Foster", "Kowalski", "Brennan" };
            string[] cars = { "Declasse Asea", "Karin Dilettante", "Bravado Buffalo", "Cheval Surge", "Vapid Stanier", "Dinka Blista", "Albany Emperor", "Western Bagger" };
            string[] insurers = { "ALDERNEY MUTUAL", "LIBERTY STATE INS.", "ATLAS AUTO GROUP", "SAN ANDREAS DIRECT" };

            int y1 = 1985 + rng.Next(0, 23);
            int m1 = 1 + rng.Next(0, 12);
            int d1 = 1 + rng.Next(0, 28);

            int y2 = 2026 + rng.Next(0, 5);
            int m2 = 1 + rng.Next(0, 12);
            int d2 = 1 + rng.Next(0, 28);

            int arch = rng.Next(0, 100);
            int archetype = 0;
            if (arch < 40) archetype = 0;      // cooperative
            else if (arch < 70) archetype = 1; // nervous
            else if (arch < 90) archetype = 2; // aggressive
            else archetype = 3;                // wanted

            int skinBase = 165 + rng.Next(0, 65);
            int hairBase = 20 + rng.Next(0, 45);

            prof = new SuspectProfile
            {
                Name = first[rng.Next(first.Length)] + " " + last[rng.Next(last.Length)],
                Dob = y1.ToString("0000") + "-" + m1.ToString("00") + "-" + d1.ToString("00"),
                Exp = y2.ToString("0000") + "-" + m2.ToString("00") + "-" + d2.ToString("00"),
                Plate = currentPlate,
                Vin = "1G1" + rng.Next(10000000, 99999999),
                VehicleModel = cars[rng.Next(cars.Length)],
                InsuranceCompany = insurers[rng.Next(insurers.Length)],
                PolicyNumber = "POL-" + rng.Next(100000, 999999),
                Wanted = archetype == 3,
                Archetype = archetype,
                SkinR = skinBase,
                SkinG = Math.Max(80, skinBase - 25),
                SkinB = Math.Max(60, skinBase - 55),
                HairR = hairBase,
                HairG = Math.Max(10, hairBase - 5),
                HairB = Math.Max(5, hairBase - 10),
                ShirtR = 40 + rng.Next(0, 140),
                ShirtG = 45 + rng.Next(0, 140),
                ShirtB = 50 + rng.Next(0, 140),
                HairStyle = rng.Next(0, 3),
                Glasses = rng.Next(0, 100) < 35,
                Beard = rng.Next(0, 100) < 45
            };

            profileCache[p.Handle] = prof;
            return prof;
        }

        void RollDownDriverWindow(Ped suspect)
        {
            try
            {
                if (suspect != null && suspect.Exists() && suspect.IsInVehicle())
                {
                    Vehicle v = suspect.CurrentVehicle;
                    if (v != null && v.Exists())
                    {
                        Function.Call(Hash.ROLL_DOWN_WINDOW, v.Handle, 0);
                    }
                }
            }
            catch { }
        }

        // ---------- ask license / registration / insurance (stays in car) ----------

        void DoAskLicense()
        {
            if (!IsOnDuty) { Say("Clock in first."); return; }

            Ped p = FindNearestSuspect();
            if (p == null) { Say("No suspect nearby."); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;
            RollDownDriverWindow(p);

            SuspectProfile prof = GetOrCreateProfile(p);
            shownProfile = prof;
            activeCard = DocCardType.License;
            cardUntil = Game.GameTime + 14000;

            PlayRadioBeeps();
            PushDispatch("Dispatch: " + Callsign + ", 10-29 Driver License: " + prof.Name + " | Plate " + prof.Plate + ".", 4500);
        }

        void DoAskRegistration()
        {
            if (!IsOnDuty) { Say("Clock in first."); return; }

            Ped p = FindNearestSuspect();
            if (p == null) { Say("No suspect nearby."); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;
            RollDownDriverWindow(p);

            SuspectProfile prof = GetOrCreateProfile(p);
            shownProfile = prof;
            activeCard = DocCardType.Registration;
            cardUntil = Game.GameTime + 14000;

            PlayRadioBeeps();
            PushDispatch("Dispatch: " + Callsign + ", checking vehicle registration for plate " + prof.Plate + ".", 4500);
        }

        void DoAskInsurance()
        {
            if (!IsOnDuty) { Say("Clock in first."); return; }

            Ped p = FindNearestSuspect();
            if (p == null) { Say("No suspect nearby."); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;
            RollDownDriverWindow(p);

            SuspectProfile prof = GetOrCreateProfile(p);
            shownProfile = prof;
            activeCard = DocCardType.Insurance;
            cardUntil = Game.GameTime + 14000;

            PlayRadioBeeps();
            PushDispatch("Dispatch: " + Callsign + ", checking proof of insurance for plate " + prof.Plate + ".", 4500);
        }

        // ---------- ask suspect questions (stays in car, unique answers) ----------

        void DoAskQuestion(int qIndex)
        {
            if (!IsOnDuty) { Say("Clock in first."); return; }

            Ped p = FindNearestSuspect();
            if (p == null) { Say("No suspect nearby."); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;
            RollDownDriverWindow(p);

            SuspectProfile prof = GetOrCreateProfile(p);
            string reply = GetSuspectReply(prof, qIndex);

            questionResponse = prof.Name + ": \"" + reply + "\"";
            questionResponseUntil = Game.GameTime + 6500;

            PlayRadioBeeps();
            PushDispatch("Callsign " + Callsign + " questioning " + prof.Name + ".", 3000);
        }

        string GetSuspectReply(SuspectProfile prof, int qIndex)
        {
            if (prof.Archetype == 0) // Cooperative
            {
                switch (qIndex)
                {
                    case 0: return "Sorry officer, I think my taillight is out.";
                    case 1: return "Just heading home from work, sir.";
                    case 2: return "No sir, nothing in the car at all.";
                    default: return "No sir, I haven't had a drop tonight.";
                }
            }
            else if (prof.Archetype == 1) // Nervous
            {
                switch (qIndex)
                {
                    case 0: return "I... I don't know, did I roll a stop sign?";
                    case 1: return "Uh, just driving around... I'm lost.";
                    case 2: return "N-no, why? Why are you asking?";
                    default: return "Maybe one beer earlier, that's all.";
                }
            }
            else if (prof.Archetype == 2) // Aggressive / Defensive
            {
                switch (qIndex)
                {
                    case 0: return "You tell me! This is profiling!";
                    case 1: return "None of your business where I'm going.";
                    case 2: return "I don't gotta answer that without a lawyer.";
                    default: return "I had a drink, so what? That legal now?";
                }
            }
            else // Wanted / Hostile
            {
                switch (qIndex)
                {
                    case 0: return "You'll never prove anything.";
                    case 1: return "Somewhere far away from you.";
                    case 2: return "Got something in the glovebox, wanna look?";
                    default: return "I ain't saying nothing else.";
                }
            }
        }

        // ---------- order out + frisk / cuff animations ----------

        void ForceSuspectOut(Ped p)
        {
            if (p == null || !p.Exists()) return;

            if (p.IsInVehicle())
            {
                Vehicle veh = p.CurrentVehicle;
                if (veh != null && veh.Exists())
                {
                    veh.IsPositionFrozen = true;
                    Vector3 exitPos = veh.Position + veh.RightVector * 1.85f - veh.ForwardVector * 0.4f;
                    World.GetGroundHeight(exitPos, out float gh);
                    if (gh > 0f) exitPos.Z = gh;

                    Function.Call(Hash.SET_VEHICLE_DOOR_OPEN, veh.Handle, 0, false, true);
                    Function.Call(Hash.CLEAR_PED_TASKS, p.Handle);
                    Function.Call(Hash.SET_PED_INTO_VEHICLE, p.Handle, 0, -2);
                    p.Position = exitPos;
                }
            }

            // Stand suspect in front of player
            Ped player = Game.Player.Character;
            if (player != null && player.Exists())
            {
                Vector3 spot = player.Position + player.ForwardVector * 1.35f;
                World.GetGroundHeight(spot, out float gh);
                if (gh > 0f) spot.Z = gh;
                p.Position = spot;
            }
        }

        void DoFrisk()
        {
            if (!IsOnDuty) { Say("Clock in first."); return; }

            Ped p = FindNearestSuspect();
            if (p == null) { Say("No suspect nearby."); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;

            if (cuffedPed == p)
            {
                Say("Suspect is already cuffed.");
                return;
            }

            ForceSuspectOut(p);

            Ped player = Game.Player.Character;
            SuspectProfile prof = GetOrCreateProfile(p);

            // Face each other
            p.Heading = player.Heading + 180f;

            Function.Call(Hash.CLEAR_PED_TASKS, p.Handle);
            Function.Call(Hash.CLEAR_PED_TASKS, player.Handle);
            Function.Call(Hash.SET_ENABLE_HANDCUFFS, p.Handle, false);

            // Pat-down / frisk paired animations
            Function.Call(Hash.TASK_PLAY_ANIM, p.Handle,
                "mp_arrest_paired", "criminal_persp_handcuff_front_0",
                8.0f, -8.0f, 2800, 0, 0.0f, false, false, false);
            Function.Call(Hash.TASK_PLAY_ANIM, player.Handle,
                "mp_arrest_paired", "cop_persp_handcuff_front_0",
                8.0f, -8.0f, 2800, 0, 0.0f, false, false, false);

            if (prof.Wanted)
            {
                friskBanner = "FRISK COMPLETE: FOUND CONTRABAND / WEAPON";
                friskBannerUntil = Game.GameTime + 5500;
                p.Weapons.Give(WeaponHash.Knife, 1, true, true);
            }
            else
            {
                friskBanner = "FRISK COMPLETE: No weapons found.";
                friskBannerUntil = Game.GameTime + 5500;
            }

            PlayRadioBeeps();
            PushDispatch("Dispatch: " + Callsign + " frisking " + prof.Name + " outside the vehicle.", 4000);
        }

        void DoCuff()
        {
            if (!IsOnDuty) { Say("Clock in first."); return; }

            Ped p = FindNearestSuspect();
            if (p == null) { Say("No suspect nearby."); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;

            ForceSuspectOut(p);

            Ped player = Game.Player.Character;
            SuspectProfile prof = GetOrCreateProfile(p);

            // Face suspect away (back to officer) for rear handcuffing
            p.Heading = player.Heading;

            Function.Call(Hash.CLEAR_PED_TASKS, p.Handle);
            Function.Call(Hash.CLEAR_PED_TASKS, player.Handle);
            Function.Call(Hash.SET_ENABLE_HANDCUFFS, p.Handle, true);

            // Back handcuff paired animations
            Function.Call(Hash.TASK_PLAY_ANIM, p.Handle,
                "mp_arrest_paired", "criminal_persp_handcuff_back_0",
                8.0f, -8.0f, 2800, 0, 0.0f, false, false, false);
            Function.Call(Hash.TASK_PLAY_ANIM, player.Handle,
                "mp_arrest_paired", "cop_persp_handcuff_back_0",
                8.0f, -8.0f, 2800, 0, 0.0f, false, false, false);

            cuffedPed = p;
            cuffAnimAppliedAt = Game.GameTime;

            Xp += 40;
            Cash += 350;
            OfficerStatus = "Suspect in Custody";
            SaveDuty();

            PlayRadioBeeps();
            PushDispatch("Dispatch: " + Callsign + " arresting " + prof.Name + ". Subject cuffed. +40 XP, +$350.", 4500);
        }

        void DoRelease()
        {
            Ped target = activePed;
            if (cuffedPed != null && cuffedPed.Exists()) target = cuffedPed;

            if (target != null && target.Exists())
            {
                Function.Call(Hash.SET_ENABLE_HANDCUFFS, target.Handle, false);
                Function.Call(Hash.CLEAR_PED_TASKS, target.Handle);
                target.BlockPermanentEvents = false;
                Function.Call(Hash.SET_PED_KEEP_TASK, target.Handle, false);
                target.MarkAsNoLongerNeeded();
            }

            if (activeVehicle != null && activeVehicle.Exists())
            {
                activeVehicle.IsPositionFrozen = false;
                Function.Call(Hash.SET_VEHICLE_ENGINE_ON, activeVehicle.Handle, true, true, false);
                activeVehicle.MarkAsNoLongerNeeded();
            }

            cuffedPed = null;
            ClearSceneState();
            Say("Subject released.");
        }

        void ClearSceneState()
        {
            activePed = null;
            cuffedPed = null;
            activeVehicle = null;
            stopVehicle = null;
            stopInProgress = false;
            stopCompleted = false;
            activeCard = DocCardType.None;
            questionResponseUntil = 0;
            friskBannerUntil = 0;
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

                // Hold horn to trigger traffic stop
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
            UpdateCuffedAnimState();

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
            DrawDocumentCard();
            DrawSubtitleOverlays();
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

        void UpdateCuffedAnimState()
        {
            if (cuffedPed == null || !cuffedPed.Exists() || cuffedPed.IsDead)
                return;

            // Once paired cuff animation finishes, loop hands-behind-back idle
            if (Game.GameTime - cuffAnimAppliedAt > 2900 && !cuffedPed.IsInVehicle())
            {
                int animTime = Function.Call<int>(Hash.GET_ENTITY_ANIM_CURRENT_TIME, cuffedPed.Handle, "mp_arresting", "idle");
                if (animTime < 0) // not playing idle yet
                {
                    Function.Call(Hash.TASK_PLAY_ANIM, cuffedPed.Handle,
                        "mp_arresting", "idle",
                        8.0f, -8.0f, -1, 1, 0.0f, false, false, false);
                }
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

        // ---------- HUD drawing ----------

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

        void DrawShiftHud()
        {
            if (!IsOnDuty) return;

            try
            {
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

                DrawRect(rx + rw - 0.030f, ry + 0.084f, 0.056f, 0.022f, 25, 145, 85, 235);
                DrawTextCentered("ON DUTY", rx + rw - 0.030f, ry + 0.074f, 0.20f, 255, 255, 255, 255);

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

        // ---------- ALDERNEY License / Registration / Insurance cards ----------

        void DrawDocumentCard()
        {
            if (activeCard == DocCardType.None || shownProfile == null || Game.GameTime >= cardUntil)
                return;

            try
            {
                float w = 0.285f;
                float h = 0.148f;
                float x = 0.018f;
                float y = 0.375f;

                // Card drop shadow + body
                DrawRect(x + w / 2f + 0.004f, y + h / 2f + 0.004f, w, h, 0, 0, 0, 130);
                DrawRect(x + w / 2f, y + h / 2f, w, h, 244, 246, 248, 252);
                DrawRect(x + w / 2f, y + 0.003f, w, 0.006f, 170, 185, 200, 255);

                if (activeCard == DocCardType.License)
                {
                    // Header: ALDERNEY  |  DRIVER LICENSE (matches reference screenshot)
                    DrawTextWrapped("ALDERNEY", x + 0.010f, y + 0.008f, 0.34f, 0.12f, 20, 32, 58, 255);
                    DrawTextWrapped("DRIVER LICENSE", x + 0.125f, y + 0.012f, 0.20f, 0.14f, 55, 70, 95, 255);
                    DrawRect(x + w / 2f, y + 0.031f, w - 0.010f, 0.002f, 35, 75, 145, 220);

                    // High-detail 3D-style portrait box
                    DrawPortraitBox(x + 0.010f, y + 0.038f, 0.072f, 0.094f, shownProfile);

                    // Fields
                    float fx = x + 0.090f;
                    DrawTextWrapped("NAME", fx, y + 0.036f, 0.17f, 0.08f, 100, 115, 135, 255);
                    DrawTextWrapped(shownProfile.Name, fx, y + 0.048f, 0.25f, 0.18f, 15, 25, 45, 255);

                    DrawTextWrapped("DOB", fx, y + 0.066f, 0.17f, 0.08f, 100, 115, 135, 255);
                    DrawTextWrapped(shownProfile.Dob, fx, y + 0.078f, 0.23f, 0.18f, 15, 25, 45, 255);

                    DrawTextWrapped("EXP", fx + 0.095f, y + 0.066f, 0.17f, 0.08f, 100, 115, 135, 255);
                    DrawTextWrapped(shownProfile.Exp, fx + 0.095f, y + 0.078f, 0.23f, 0.18f, 15, 25, 45, 255);

                    // Signature line + hologram strip + barcode
                    DrawRect(x + w / 2f, y + 0.124f, w - 0.020f, 0.0015f, 120, 130, 140, 200);
                    // Fake signature squiggle segments
                    DrawRect(x + 0.030f, y + 0.118f, 0.018f, 0.002f, 25, 35, 55, 220);
                    DrawRect(x + 0.046f, y + 0.120f, 0.014f, 0.002f, 25, 35, 55, 220);
                    DrawRect(x + 0.058f, y + 0.117f, 0.012f, 0.002f, 25, 35, 55, 220);

                    // Status / flag bar
                    if (shownProfile.Wanted)
                    {
                        DrawRect(x + w - 0.052f, y + 0.114f, 0.092f, 0.018f, 185, 30, 35, 235);
                        DrawTextCentered("SUSPENDED / WANTED", x + w - 0.006f, y + 0.110f, 0.18f, 255, 255, 255, 255);
                    }
                    else
                    {
                        DrawRect(x + w - 0.052f, y + 0.114f, 0.092f, 0.018f, 25, 130, 65, 225);
                        DrawTextCentered("VALID LICENSE", x + w - 0.006f, y + 0.110f, 0.18f, 255, 255, 255, 255);
                    }

                    // Bottom microprint/barcode
                    for (int i = 0; i < 18; i++)
                    {
                        int bh = 8 + (i * 7 + shownProfile.Vin.Length) % 12;
                        DrawRect(x + 0.014f + i * 0.006f, y + 0.136f, 0.002f, 0.008f, 30, 35, 45, 220);
                    }
                }
                else if (activeCard == DocCardType.Registration)
                {
                    DrawRect(x + w / 2f, y + 0.018f, w, 0.032f, 28, 72, 140, 250);
                    DrawTextWrapped("ALDERNEY  DMV", x + 0.010f, y + 0.006f, 0.28f, 0.12f, 255, 255, 255, 255);
                    DrawTextWrapped("VEHICLE REGISTRATION", x + 0.115f, y + 0.010f, 0.20f, 0.14f, 210, 230, 255, 250);

                    DrawTextWrapped("PLATE:  " + shownProfile.Plate, x + 0.014f, y + 0.044f, 0.27f, 0.24f, 15, 25, 45, 255);
                    DrawTextWrapped("VEHICLE:  " + shownProfile.VehicleModel, x + 0.014f, y + 0.064f, 0.23f, 0.24f, 20, 30, 50, 255);
                    DrawTextWrapped("REGISTERED OWNER:  " + shownProfile.Name, x + 0.014f, y + 0.084f, 0.23f, 0.24f, 20, 30, 50, 255);
                    DrawTextWrapped("VIN:  " + shownProfile.Vin, x + 0.014f, y + 0.104f, 0.22f, 0.24f, 20, 30, 50, 255);
                    DrawTextWrapped("STATUS:  VALID REGISTRATION", x + 0.014f, y + 0.124f, 0.22f, 0.24f, 25, 125, 60, 255);
                }
                else if (activeCard == DocCardType.Insurance)
                {
                    DrawRect(x + w / 2f, y + 0.018f, w, 0.032f, 32, 110, 65, 250);
                    DrawTextWrapped("ALDERNEY INSURANCE", x + 0.010f, y + 0.006f, 0.26f, 0.15f, 255, 255, 255, 255);
                    DrawTextWrapped("PROOF OF INSURANCE", x + 0.130f, y + 0.010f, 0.19f, 0.12f, 220, 250, 230, 250);

                    DrawTextWrapped("CARRIER:  " + shownProfile.InsuranceCompany, x + 0.014f, y + 0.044f, 0.24f, 0.25f, 15, 25, 45, 255);
                    DrawTextWrapped("POLICY #:  " + shownProfile.PolicyNumber, x + 0.014f, y + 0.066f, 0.24f, 0.25f, 15, 25, 45, 255);
                    DrawTextWrapped("INSURED:  " + shownProfile.Name, x + 0.014f, y + 0.088f, 0.24f, 0.25f, 15, 25, 45, 255);
                    DrawTextWrapped("PLATE:  " + shownProfile.Plate, x + 0.014f, y + 0.110f, 0.24f, 0.25f, 15, 25, 45, 255);
                    DrawTextWrapped("COVERAGE:  ACTIVE / LIABILITY", x + 0.014f, y + 0.130f, 0.21f, 0.25f, 25, 125, 60, 255);
                }
            }
            catch { }
        }

        // Composite 3D-ish mugshot portrait
        void DrawPortraitBox(float px, float py, float pw, float ph, SuspectProfile prof)
        {
            // Background gradient (studio blue-gray)
            DrawRect(px + pw / 2f, py + ph / 2f, pw, ph, 75, 92, 115, 255);
            DrawRect(px + pw / 2f, py + ph * 0.25f, pw, ph * 0.5f, 115, 135, 160, 160);
            DrawRect(px + pw / 2f, py + ph * 0.80f, pw, ph * 0.35f, 40, 52, 70, 220);

            // Suit shoulders
            DrawRect(px + pw / 2f, py + ph * 0.89f, pw * 0.86f, ph * 0.26f, prof.ShirtR, prof.ShirtG, prof.ShirtB, 255);
            DrawRect(px + pw * 0.36f, py + ph * 0.88f, pw * 0.26f, ph * 0.22f, 25, 32, 45, 240);
            DrawRect(px + pw * 0.64f, py + ph * 0.88f, pw * 0.26f, ph * 0.22f, 25, 32, 45, 240);
            // White shirt collar + tie
            DrawRect(px + pw / 2f, py + ph * 0.82f, pw * 0.26f, ph * 0.18f, 230, 235, 240, 255);
            DrawRect(px + pw / 2f, py + ph * 0.90f, pw * 0.09f, ph * 0.14f, 145, 30, 35, 255);

            // Neck with shadow
            DrawRect(px + pw / 2f, py + ph * 0.71f, pw * 0.30f, ph * 0.16f, Math.Max(40, prof.SkinR - 35), Math.Max(30, prof.SkinG - 35), Math.Max(20, prof.SkinB - 30), 255);

            // Ears
            DrawRect(px + pw * 0.27f, py + ph * 0.49f, pw * 0.10f, ph * 0.15f, Math.Max(40, prof.SkinR - 20), Math.Max(30, prof.SkinG - 20), Math.Max(20, prof.SkinB - 15), 255);
            DrawRect(px + pw * 0.73f, py + ph * 0.49f, pw * 0.10f, ph * 0.15f, Math.Max(40, prof.SkinR - 20), Math.Max(30, prof.SkinG - 20), Math.Max(20, prof.SkinB - 15), 255);

            // Face base + 3D side shadow + cheek highlight
            DrawRect(px + pw / 2f, py + ph * 0.49f, pw * 0.42f, ph * 0.42f, prof.SkinR, prof.SkinG, prof.SkinB, 255);
            DrawRect(px + pw * 0.62f, py + ph * 0.50f, pw * 0.16f, ph * 0.40f, Math.Max(30, prof.SkinR - 30), Math.Max(20, prof.SkinG - 28), Math.Max(15, prof.SkinB - 25), 210);
            DrawRect(px + pw * 0.43f, py + ph * 0.47f, pw * 0.14f, ph * 0.18f, Math.Min(250, prof.SkinR + 18), Math.Min(240, prof.SkinG + 16), Math.Min(230, prof.SkinB + 14), 90);

            // Jaw / chin contour
            DrawRect(px + pw / 2f, py + ph * 0.66f, pw * 0.30f, ph * 0.08f, Math.Max(35, prof.SkinR - 18), Math.Max(25, prof.SkinG - 18), Math.Max(15, prof.SkinB - 15), 255);

            // Hair
            if (prof.HairStyle == 0)
            {
                DrawRect(px + pw / 2f, py + ph * 0.27f, pw * 0.46f, ph * 0.13f, prof.HairR, prof.HairG, prof.HairB, 255);
                DrawRect(px + pw * 0.30f, py + ph * 0.36f, pw * 0.10f, ph * 0.16f, prof.HairR, prof.HairG, prof.HairB, 255);
                DrawRect(px + pw * 0.70f, py + ph * 0.36f, pw * 0.10f, ph * 0.16f, prof.HairR, prof.HairG, prof.HairB, 255);
            }
            else if (prof.HairStyle == 1)
            {
                // Buzz cut / short
                DrawRect(px + pw / 2f, py + ph * 0.28f, pw * 0.44f, ph * 0.09f, prof.HairR, prof.HairG, prof.HairB, 255);
            }
            else
            {
                // Slightly fuller top
                DrawRect(px + pw / 2f, py + ph * 0.25f, pw * 0.48f, ph * 0.14f, prof.HairR, prof.HairG, prof.HairB, 255);
                DrawRect(px + pw * 0.34f, py + ph * 0.26f, pw * 0.20f, ph * 0.08f, prof.HairR, prof.HairG, prof.HairB, 255);
                DrawRect(px + pw * 0.66f, py + ph * 0.26f, pw * 0.20f, ph * 0.08f, prof.HairR, prof.HairG, prof.HairB, 255);
            }

            // Eyebrows
            DrawRect(px + pw * 0.41f, py + ph * 0.44f, pw * 0.11f, ph * 0.025f, prof.HairR, prof.HairG, prof.HairB, 255);
            DrawRect(px + pw * 0.59f, py + ph * 0.44f, pw * 0.11f, ph * 0.025f, prof.HairR, prof.HairG, prof.HairB, 255);

            // Eyes (white + iris)
            DrawRect(px + pw * 0.41f, py + ph * 0.47f, pw * 0.09f, ph * 0.04f, 235, 238, 242, 255);
            DrawRect(px + pw * 0.59f, py + ph * 0.47f, pw * 0.09f, ph * 0.04f, 235, 238, 242, 255);
            DrawRect(px + pw * 0.415f, py + ph * 0.47f, pw * 0.035f, ph * 0.038f, 35, 45, 55, 255);
            DrawRect(px + pw * 0.585f, py + ph * 0.47f, pw * 0.035f, ph * 0.038f, 35, 45, 55, 255);

            if (prof.Glasses)
            {
                DrawRect(px + pw * 0.41f, py + ph * 0.47f, pw * 0.11f, ph * 0.05f, 20, 25, 32, 235);
                DrawRect(px + pw * 0.59f, py + ph * 0.47f, pw * 0.11f, ph * 0.05f, 20, 25, 32, 235);
                DrawRect(px + pw / 2f, py + ph * 0.47f, pw * 0.08f, ph * 0.015f, 20, 25, 32, 235);
            }

            // Nose bridge shadow + tip highlight
            DrawRect(px + pw * 0.52f, py + ph * 0.53f, pw * 0.045f, ph * 0.10f, Math.Max(30, prof.SkinR - 30), Math.Max(20, prof.SkinG - 28), Math.Max(15, prof.SkinB - 25), 180);
            DrawRect(px + pw * 0.50f, py + ph * 0.58f, pw * 0.06f, ph * 0.03f, Math.Min(250, prof.SkinR + 15), Math.Min(240, prof.SkinG + 12), Math.Min(230, prof.SkinB + 10), 110);

            // Mouth
            DrawRect(px + pw / 2f, py + ph * 0.64f, pw * 0.16f, ph * 0.022f, Math.Max(35, prof.SkinR - 45), Math.Max(20, prof.SkinG - 40), Math.Max(20, prof.SkinB - 35), 230);

            if (prof.Beard)
            {
                DrawRect(px + pw / 2f, py + ph * 0.65f, pw * 0.34f, ph * 0.10f, prof.HairR, prof.HairG, prof.HairB, 170);
            }

            // Photo border frame
            DrawRect(px + pw / 2f, py, pw + 0.002f, 0.002f, 90, 100, 115, 220);
            DrawRect(px + pw / 2f, py + ph, pw + 0.002f, 0.002f, 90, 100, 115, 220);
            DrawRect(px, py + ph / 2f, 0.002f, ph + 0.002f, 90, 100, 115, 220);
            DrawRect(px + pw, py + ph / 2f, 0.002f, ph + 0.002f, 90, 100, 115, 220);
        }

        void DrawSubtitleOverlays()
        {
            try
            {
                // Suspect dialogue box above CAD
                if (!string.IsNullOrEmpty(questionResponse) && Game.GameTime < questionResponseUntil)
                {
                    float w = 0.285f;
                    float h = 0.040f;
                    float x = 0.018f;
                    float y = 0.325f;

                    DrawRect(x + w / 2f, y + h / 2f, w, h, 14, 20, 32, 220);
                    DrawRect(x + 0.003f, y + h / 2f, 0.004f, h - 0.006f, 245, 195, 65, 240);
                    DrawTextWrapped(questionResponse, x + 0.010f, y + 0.006f, 0.23f, 0.26f, 255, 240, 190, 255);
                }

                // Frisk result banner
                if (!string.IsNullOrEmpty(friskBanner) && Game.GameTime < friskBannerUntil)
                {
                    DrawRect(0.5f, 0.82f, 0.36f, 0.040f, 15, 22, 34, 225);
                    DrawTextCentered(friskBanner, 0.5f, 0.808f, 0.28f, 255, 225, 140, 255);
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

        // ---------- in-game audio ----------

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
