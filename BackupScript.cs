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
            public int Archetype;
        }

        class PendingAnim
        {
            public string Dict;
            public Action OnReady;
            public int Deadline;
        }

        const int MaxUnits = 4;
        const int EnRouteTimeoutMs = 90000;
        const int ExitCarTimeoutMs = 6500;
        const int EnterCarWarpMs = 10000;
        const int LeaveTimeoutMs = 40000;
        const float StationClockInRadius = 22f;
        const int KeyE = 38;
        static readonly Vector3 StationPos = new Vector3(441.0f, -982.0f, 30.68f);

        readonly ObjectPool pool = new ObjectPool();
        readonly NativeMenu menu = new NativeMenu("PATROL", "Duty, Stops & Backup");
        readonly List<Unit> units = new List<Unit>();
        readonly Dictionary<int, SuspectProfile> profileCache = new Dictionary<int, SuspectProfile>();
        readonly Random rng = new Random();
        readonly string savePath;

        Blip stationBlip;

        public bool IsOnDuty;
        public string Callsign = "SAM-44";
        public string Rank = "Officer";
        public int Xp;
        public int Cash;
        public int Bank = 929;
        public int TrafficStopsDone;
        public int TrafficStopGoal = 3;
        public string OfficerStatus = "Off Duty";
        public DateTime ShiftStartUtc = DateTime.UtcNow;

        string dispatchMessage = "";
        int dispatchMessageUntil;

        Vehicle stopVehicle;
        Vector3 stopTarget;
        float stopHeading;
        bool stopInProgress;
        int stopStartTime;
        string currentPlate = "28VHJ737";
        int hornHoldStart;
        int hornCooldownUntil;

        Ped activePed;
        Ped cuffedPed;
        Ped friskedPed;
        int cuffAnimAppliedAt;
        bool cuffIdleSet;
        Vehicle activeVehicle;

        SuspectProfile shownProfile;
        string[] idLines;
        int idUntil;

        string questionResponse = "";
        int questionResponseUntil;
        string friskBanner = "";
        int friskBannerUntil;

        PendingAnim pendingAnim;

        Ped promptPed;
        string promptText = "";
        bool promptIsDriver;

        public BackupScript()
        {
            string baseDir = AppContext.BaseDirectory;
            if (string.IsNullOrEmpty(baseDir)) baseDir = ".";
            savePath = Path.Combine(baseDir, "PatrolDuty.txt");

            LoadDuty();

            var clockIn = new NativeItem("Clock In (" + Callsign + ")", "Must be at Mission Row PD.");
            var clockOut = new NativeItem("Clock Out", "End shift, go off duty.");
            var trafficStop = new NativeItem("Traffic Stop (Nearest Vehicle)", "Also triggered by holding Horn in a car.");
            var askLicense = new NativeItem("Ask Driver License", "Shows ID as text.");
            var askReg = new NativeItem("Ask Vehicle Registration", "Shows registration as text.");
            var askIns = new NativeItem("Ask Proof of Insurance", "Shows insurance as text.");
            var qStop = new NativeItem("Q: Why did I stop you?", "Ask suspect.");
            var qHeading = new NativeItem("Q: Where are you heading?", "Ask suspect.");
            var qWeapons = new NativeItem("Q: Any weapons?", "Ask suspect.");
            var qDrink = new NativeItem("Q: Have you been drinking?", "Ask suspect.");
            var frisk = new NativeItem("Order Out & Frisk", "Suspect exits, pat-down.");
            var cuff = new NativeItem("Order Out & Cuff", "Handcuffs and detained.");
            var release = new NativeItem("Release Subject", "Release and clear scene.");
            var code2 = new NativeItem("Request backup - Code 2", "Calm response, no siren.");
            var code3 = new NativeItem("Request backup - Code 3", "Lights and siren.");
            var follow = new NativeItem("Officers follow me", "Walk behind you.");
            var hold = new NativeItem("Officers hold here", "Hold current position.");
            var cancel = new NativeItem("Cancel backup", "All units return to patrol.");

            clockIn.Activated += (s, e) => { menu.Visible = false; Safe(ClockIn); };
            clockOut.Activated += (s, e) => { menu.Visible = false; Safe(ClockOut); };
            trafficStop.Activated += (s, e) => { menu.Visible = false; Safe(DoTrafficStop); };
            askLicense.Activated += (s, e) => { menu.Visible = false; Safe(() => DoAskDocument(0)); };
            askReg.Activated += (s, e) => { menu.Visible = false; Safe(() => DoAskDocument(1)); };
            askIns.Activated += (s, e) => { menu.Visible = false; Safe(() => DoAskDocument(2)); };
            qStop.Activated += (s, e) => { menu.Visible = false; Safe(() => DoAskQuestion(0)); };
            qHeading.Activated += (s, e) => { menu.Visible = false; Safe(() => DoAskQuestion(1)); };
            qWeapons.Activated += (s, e) => { menu.Visible = false; Safe(() => DoAskQuestion(2)); };
            qDrink.Activated += (s, e) => { menu.Visible = false; Safe(() => DoAskQuestion(3)); };
            frisk.Activated += (s, e) => { menu.Visible = false; Safe(DoFrisk); };
            cuff.Activated += (s, e) => { menu.Visible = false; Safe(DoCuff); };
            release.Activated += (s, e) => { menu.Visible = false; Safe(DoRelease); };
            code2.Activated += (s, e) => { menu.Visible = false; Safe(() => Request(false)); };
            code3.Activated += (s, e) => { menu.Visible = false; Safe(() => Request(true)); };
            follow.Activated += (s, e) => { menu.Visible = false; Safe(() => SetFollow(true)); };
            hold.Activated += (s, e) => { menu.Visible = false; Safe(() => SetFollow(false)); };
            cancel.Activated += (s, e) => { menu.Visible = false; Safe(DismissAll); };

            foreach (NativeItem item in new[] { clockIn, clockOut, trafficStop, askLicense, askReg, askIns,
                qStop, qHeading, qWeapons, qDrink, frisk, cuff, release, code2, code3, follow, hold, cancel })
            {
                menu.Add(item);
            }
            pool.Add(menu);

            Tick += OnTick;
            Aborted += OnAborted;
            HookKeys();

            if (IsOnDuty)
            {
                ApplyCopStatus(true);
                OfficerStatus = "In Service";
                PushDispatch("Dispatch: " + Callsign + ", shift restored.", 4000);
            }
            else
            {
                EnsureStationBlip(true);
                Say("PatrolBackup loaded. Go to Mission Row PD to clock in (F10).");
            }
        }

        // Runs an action and shows any error as a subtitle instead of crashing the game.
        void Safe(Action action)
        {
            try { action(); }
            catch (Exception ex) { Say("PatrolBackup error: " + ex.Message); }
        }

        // ---------- animation loading ----------

        // Requests an animation dictionary and runs onReady once it is loaded.
        // Playing before the dictionary loads is why the earlier animations did nothing.
        void RequestAnim(string dict, Action onReady)
        {
            Function.Call(Hash.REQUEST_ANIM_DICT, dict);
            if (Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, dict))
            {
                onReady();
                return;
            }
            pendingAnim = new PendingAnim
            {
                Dict = dict,
                OnReady = onReady,
                Deadline = Game.GameTime + 3000
            };
        }

        void ProcessPendingAnim()
        {
            if (pendingAnim == null) return;

            if (Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, pendingAnim.Dict))
            {
                PendingAnim a = pendingAnim;
                pendingAnim = null;
                a.OnReady();
            }
            else if (Game.GameTime > pendingAnim.Deadline)
            {
                pendingAnim = null;
                PushDispatch("Dispatch: Animation failed to load. Try again.", 3000);
            }
        }

        // ---------- save and load ----------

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

        // ---------- station and duty ----------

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
                    }
                }
                else if (stationBlip != null && stationBlip.Exists())
                {
                    stationBlip.Delete();
                    stationBlip = null;
                }
            }
            catch { }
        }

        bool IsAtStation()
        {
            Ped player = Game.Player.Character;
            return player != null && player.Exists() && player.Position.DistanceTo(StationPos) <= StationClockInRadius;
        }

        void ClockIn()
        {
            if (IsOnDuty)
            {
                PushDispatch("Dispatch: " + Callsign + ", you are already 10-8.", 3000);
                return;
            }
            if (!IsAtStation())
            {
                PushDispatch("Dispatch: Go to Mission Row Police Station to clock in.", 4000);
                return;
            }

            IsOnDuty = true;
            ShiftStartUtc = DateTime.UtcNow;
            OfficerStatus = "In Service";
            SaveDuty();
            EnsureStationBlip(false);
            ApplyCopStatus(true);
            GiveDutyGear();
            PushDispatch("Dispatch: " + Callsign + ", 10-41. You are In Service.", 4000);
        }

        void ClockOut()
        {
            if (!IsOnDuty)
            {
                PushDispatch("Dispatch: " + Callsign + ", you are already 10-42.", 3000);
                return;
            }
            IsOnDuty = false;
            OfficerStatus = "Off Duty";
            SaveDuty();
            ApplyCopStatus(false);
            DismissAllInternal();
            ClearSceneState();
            EnsureStationBlip(true);
            PushDispatch("Dispatch: " + Callsign + ", 10-42. Off duty.", 4000);
        }

        void ApplyCopStatus(bool on)
        {
            try
            {
                Ped player = Game.Player.Character;
                if (player == null || !player.Exists()) return;

                if (on)
                {
                    Function.Call(Hash.SET_PED_RELATIONSHIP_GROUP_HASH, player.Handle, (Hash)(uint)Game.GenerateHash("COP"));
                    Function.Call(Hash.SET_PED_AS_COP, player.Handle, true);
                    Function.Call(Hash.SET_POLICE_IGNORE_PLAYER, Game.Player.Handle, true);
                    Function.Call(Hash.SET_PLAYER_WANTED_LEVEL, Game.Player.Handle, 0, false);
                }
                else
                {
                    Function.Call(Hash.SET_PED_RELATIONSHIP_GROUP_HASH, player.Handle, (Hash)(uint)Game.GenerateHash("PLAYER"));
                    Function.Call(Hash.SET_PED_AS_COP, player.Handle, false);
                    Function.Call(Hash.SET_POLICE_IGNORE_PLAYER, Game.Player.Handle, false);
                }
            }
            catch { }
        }

        void GiveDutyGear()
        {
            Ped player = Game.Player.Character;
            if (player == null || !player.Exists()) return;
            player.Weapons.Give(WeaponHash.Pistol, 120, false, true);
            player.Weapons.Give(WeaponHash.StunGun, 1, false, true);
            player.Weapons.Give(WeaponHash.Flashlight, 1, false, true);
        }

        // ---------- input ----------

        void HookKeys()
        {
            try
            {
                EventInfo ev = typeof(Script).GetEvent("KeyDown");
                MethodInfo handler = typeof(BackupScript).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
                Delegate d = Delegate.CreateDelegate(ev.EventHandlerType, this, handler);
                ev.AddEventHandler(this, d);
            }
            catch { }
        }

        void OnKeyDown(object sender, EventArgs e)
        {
            try
            {
                object code = e.GetType().GetProperty("KeyCode").GetValue(e, null);
                if (Convert.ToInt32(code) == 121) menu.Visible = !menu.Visible; // F10
            }
            catch { }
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
                scene.X, scene.Y, scene.Z, outPos, outHeading, 1, 3.0f, 0);

            Vector3 node = outPos.GetResult<Vector3>();
            float nodeHeading = outHeading.GetResult<float>();
            if (!ok || node == Vector3.Zero) return false;

            double rad = nodeHeading * Math.PI / 180.0;
            Vector3 forward = new Vector3((float)(-Math.Sin(rad)), (float)Math.Cos(rad), 0f);
            Vector3 right = new Vector3((float)Math.Cos(rad), (float)Math.Sin(rad), 0f);

            float along = ((slot % 2 == 0) ? 1f : -1f) * (1.5f + (slot / 2) * 4.0f);
            float curbSide = (slot % 2 == 0) ? 4.2f : -4.2f;

            Vector3 spot = node + forward * along + right * curbSide;
            World.GetGroundHeight(spot, out float ground);
            if (ground > 0f) spot.Z = ground;

            parkSpot = spot;
            parkHeading = NormalizeHeading(nodeHeading);
            return true;
        }

        void Request(bool code3)
        {
            if (!IsOnDuty)
            {
                PushDispatch("Dispatch: You are off duty. Clock in first.", 3000);
                return;
            }
            if (units.Count >= MaxUnits)
            {
                PushDispatch("Dispatch: Max backup units assigned.", 3000);
                return;
            }

            Ped player = Game.Player.Character;
            Vector3 scene = player.Position;
            int slot = units.Count;

            if (!FindCurbsideParking(scene, slot, out Vector3 parkSpot, out float parkHeading))
            {
                PushDispatch("Dispatch: No parking spot found.", 3000);
                return;
            }

            Vector3 spawn = World.GetNextPositionOnStreet(scene.Around(110f + slot * 20f));
            if (spawn == Vector3.Zero)
            {
                PushDispatch("Dispatch: No road found for unit.", 3000);
                return;
            }

            Model carModel = new Model(slot % 2 == 0 ? VehicleHash.Police2 : VehicleHash.Police);
            Model copModel = new Model(PedHash.Cop01SMY);
            if (!carModel.Request(2500) || !copModel.Request(2500))
            {
                PushDispatch("Dispatch: Model failed to load.", 3000);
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
            Function.Call(Hash.SET_PED_RELATIONSHIP_GROUP_HASH, cop.Handle, (Hash)(uint)Game.GenerateHash("COP"));
            Function.Call(Hash.SET_PED_AS_COP, cop.Handle, true);
            Function.Call(Hash.SET_DRIVER_ABILITY, cop.Handle, 1.0f);
            Function.Call(Hash.SET_DRIVER_AGGRESSIVENESS, cop.Handle, code3 ? 0.25f : 0.0f);

            car.IsSirenActive = code3;
            Blip blip = car.AddBlip();
            blip.Color = BlipColor.Blue;
            blip.Name = "Backup";

            float speed = code3 ? 16f : 11f;
            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE,
                cop.Handle, car.Handle, parkSpot.X, parkSpot.Y, parkSpot.Z, speed, 786603, 6f);

            units.Add(new Unit
            {
                Officer = cop,
                Car = car,
                State = UnitState.EnRoute,
                Scene = scene,
                ParkSpot = parkSpot,
                Post = ComputePostAroundPlayer(slot),
                StateStart = Game.GameTime,
                Slot = slot
            });

            OfficerStatus = code3 ? "Priority Response" : "In Service";
            PushDispatch(code3 ? "Dispatch: Code 3 backup en route." : "Dispatch: Code 2 backup en route.", 4000);
        }

        Vector3 ComputePostAroundPlayer(int slot)
        {
            Ped player = Game.Player.Character;
            Vector3 center = player.Position;
            double angle = slot * (Math.PI / 2.0) + Math.PI / 4.0;
            Vector3 post = center + new Vector3((float)Math.Cos(angle) * 2.6f, (float)Math.Sin(angle) * 2.6f, 0f);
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
            else PushDispatch(follow ? "Dispatch: Officers following." : "Dispatch: Officers holding position.", 2500);
        }

        void DismissAll()
        {
            if (units.Count == 0)
            {
                PushDispatch("Dispatch: No backup units assigned.", 2500);
                return;
            }
            DismissAllInternal();
            PushDispatch("Dispatch: Backup released.", 3000);
        }

        void DismissAllInternal()
        {
            foreach (Unit u in units)
            {
                if (u.State == UnitState.Leaving || !Alive(u)) continue;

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

        bool FindCurbSpotForVehicle(Vehicle v, out Vector3 spot, out float heading)
        {
            spot = Vector3.Zero;
            heading = 0f;

            OutputArgument outPos = new OutputArgument();
            OutputArgument outHeading = new OutputArgument();
            bool ok = Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING,
                v.Position.X, v.Position.Y, v.Position.Z, outPos, outHeading, 1, 3.0f, 0);

            Vector3 node = outPos.GetResult<Vector3>();
            float nodeHeading = outHeading.GetResult<float>();
            if (!ok || node == Vector3.Zero) return false;

            double rad = nodeHeading * Math.PI / 180.0;
            Vector3 right = new Vector3((float)Math.Cos(rad), (float)Math.Sin(rad), 0f);
            Vector3 roadForward = new Vector3((float)(-Math.Sin(rad)), (float)Math.Cos(rad), 0f);

            float side = Vector3.Dot(right, v.RightVector) >= 0f ? 1f : -1f;
            spot = node + right * (4.2f * side);
            World.GetGroundHeight(spot, out float gh);
            if (gh > 0f) spot.Z = gh;

            float h = nodeHeading;
            if (Vector3.Dot(roadForward, v.ForwardVector) < 0f) h += 180f;
            heading = NormalizeHeading(h);
            return true;
        }

        Vehicle FindNearestVehicleAhead()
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
                if (player.IsInVehicle() && v == player.CurrentVehicle) continue;
                if (IsBackupCar(v)) continue;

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

        bool IsBackupCar(Vehicle v)
        {
            foreach (Unit u in units)
                if (u.Car == v) return true;
            return false;
        }

        void DoTrafficStop()
        {
            if (!IsOnDuty)
            {
                PushDispatch("Dispatch: Clock in first.", 2500);
                return;
            }
            if (stopInProgress)
            {
                PushDispatch("Dispatch: Traffic stop already in progress.", 2500);
                return;
            }

            Vehicle v = FindNearestVehicleAhead();
            if (v == null)
            {
                PushDispatch("Dispatch: No vehicle ahead to stop.", 2500);
                return;
            }

            Ped driver = v.Driver;
            if (driver == null || !driver.Exists()) return;

            activeVehicle = v;
            stopVehicle = v;
            activePed = driver;
            cuffedPed = null;
            friskedPed = null;

            string plate = v.Mods.LicensePlate;
            if (string.IsNullOrEmpty(plate)) plate = "SA" + rng.Next(10000, 99999);
            currentPlate = plate;

            v.IsPersistent = true;
            driver.IsPersistent = true;
            driver.BlockPermanentEvents = true;

            Vector3 target;
            float targetHeading;
            if (!FindCurbSpotForVehicle(v, out target, out targetHeading))
            {
                target = v.Position + v.RightVector * 4f;
                targetHeading = v.Heading;
            }

            stopTarget = target;
            stopHeading = targetHeading;
            stopInProgress = true;
            stopStartTime = Game.GameTime;

            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE,
                driver.Handle, v.Handle, target.X, target.Y, target.Z, 9f, 786603, 3.5f);

            OfficerStatus = "Traffic Stop";
            PushDispatch("Dispatch: " + Callsign + ", attempting traffic stop. Plate " + currentPlate + ".", 4000);
        }

        void UpdateTrafficStopState()
        {
            if (!stopInProgress || stopVehicle == null || !stopVehicle.Exists()) return;

            float dist = stopVehicle.Position.DistanceTo(stopTarget);
            int elapsed = Game.GameTime - stopStartTime;

            if (dist < 3.5f && stopVehicle.Speed < 1.5f)
            {
                FinishTrafficStop(stopVehicle);
            }
            else if (elapsed > 9000)
            {
                stopVehicle.Position = stopTarget;
                stopVehicle.Heading = stopHeading;
                FinishTrafficStop(stopVehicle);
            }
        }

        void FinishTrafficStop(Vehicle v)
        {
            if (v == null || !v.Exists()) return;

            Function.Call(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, v.Handle);
            Function.Call(Hash.SET_VEHICLE_ENGINE_ON, v.Handle, false, true, false);
            v.IsPositionFrozen = true;

            stopInProgress = false;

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

            PushDispatch("Dispatch: " + Callsign + " on location. Plate " + currentPlate + ".", 5000);
        }

        // ---------- suspect ----------

        Ped FindNearestSuspect()
        {
            Ped player = Game.Player.Character;
            if (player == null || !player.Exists()) return null;

            if (activePed != null && activePed.Exists() && !activePed.IsDead
                && activePed.Position.DistanceTo(player.Position) < 22f)
                return activePed;

            Ped[] peds = World.GetNearbyPeds(player.Position, 9f);
            Ped best = null;
            float bestDist = float.MaxValue;
            foreach (Ped p in peds)
            {
                if (p == null || !p.Exists() || p.IsDead || p == player) continue;
                if (IsBackupOfficer(p)) continue;
                float d = p.Position.DistanceTo(player.Position);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = p;
                }
            }
            return best;
        }

        bool IsBackupOfficer(Ped p)
        {
            foreach (Unit u in units)
                if (u.Officer == p) return true;
            return false;
        }

        SuspectProfile GetOrCreateProfile(Ped p)
        {
            SuspectProfile prof;
            if (profileCache.TryGetValue(p.Handle, out prof))
            {
                prof.Plate = currentPlate;
                return prof;
            }

            string[] first = { "Johnny", "Marcus", "Tina", "Sarah", "David", "Elena", "Aria", "Kevin", "Monica", "Liam", "Chloe" };
            string[] last = { "Carter", "Venito", "Miller", "Reyes", "Brooks", "Stone", "Hale", "Vance", "Lopez", "Foster", "Brennan" };
            string[] cars = { "Declasse Asea", "Karin Dilettante", "Bravado Buffalo", "Cheval Surge", "Vapid Stanier", "Dinka Blista" };
            string[] insurers = { "ALDERNEY MUTUAL", "LIBERTY STATE INS.", "ATLAS AUTO GROUP", "SAN ANDREAS DIRECT" };

            int arch = rng.Next(0, 100);
            int archetype = arch < 40 ? 0 : arch < 70 ? 1 : arch < 90 ? 2 : 3;

            prof = new SuspectProfile
            {
                Name = first[rng.Next(first.Length)] + " " + last[rng.Next(last.Length)],
                Dob = (1985 + rng.Next(0, 23)).ToString("0000") + "-" + (1 + rng.Next(0, 12)).ToString("00") + "-" + (1 + rng.Next(0, 28)).ToString("00"),
                Exp = (2027 + rng.Next(0, 4)).ToString("0000") + "-" + (1 + rng.Next(0, 12)).ToString("00") + "-" + (1 + rng.Next(0, 28)).ToString("00"),
                Plate = currentPlate,
                Vin = "1G1" + rng.Next(10000000, 99999999),
                VehicleModel = cars[rng.Next(cars.Length)],
                InsuranceCompany = insurers[rng.Next(insurers.Length)],
                PolicyNumber = "POL-" + rng.Next(100000, 999999),
                Wanted = archetype == 3,
                Archetype = archetype
            };

            profileCache[p.Handle] = prof;
            return prof;
        }

        void RollDownWindow(Ped suspect)
        {
            if (suspect.IsInVehicle())
            {
                Vehicle v = suspect.CurrentVehicle;
                if (v != null && v.Exists()) Function.Call(Hash.ROLL_DOWN_WINDOW, v.Handle, 0);
            }
        }

        // Shows the document as plain text. type: 0 license, 1 registration, 2 insurance.
        void DoAskDocument(int type)
        {
            if (!IsOnDuty) { PushDispatch("Dispatch: Clock in first.", 2500); return; }

            Ped p = FindNearestSuspect();
            if (p == null) { PushDispatch("Dispatch: No suspect nearby.", 2500); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;
            RollDownWindow(p);

            SuspectProfile prof = GetOrCreateProfile(p);
            shownProfile = prof;
            idLines = BuildDocumentLines(prof, type);
            idUntil = Game.GameTime + 12000;

            string what = type == 0 ? "driver license" : type == 1 ? "vehicle registration" : "proof of insurance";
            PushDispatch("Dispatch: " + Callsign + ", checking " + what + " for plate " + prof.Plate + ".", 3000);
        }

        string[] BuildDocumentLines(SuspectProfile prof, int type)
        {
            if (type == 0)
            {
                return new[]
                {
                    "ALDERNEY DRIVER LICENSE",
                    "Name: " + prof.Name,
                    "DOB: " + prof.Dob + "   EXP: " + prof.Exp,
                    "Status: " + (prof.Wanted ? "SUSPENDED / WANTED" : "VALID LICENSE")
                };
            }
            if (type == 1)
            {
                return new[]
                {
                    "ALDERNEY DMV - REGISTRATION",
                    "Plate: " + prof.Plate + "   Vehicle: " + prof.VehicleModel,
                    "Owner: " + prof.Name,
                    "VIN: " + prof.Vin,
                    "Status: VALID"
                };
            }
            return new[]
            {
                "ALDERNEY INSURANCE - PROOF OF INSURANCE",
                "Carrier: " + prof.InsuranceCompany,
                "Policy: " + prof.PolicyNumber + "   Plate: " + prof.Plate,
                "Insured: " + prof.Name,
                "Coverage: ACTIVE"
            };
        }

        void DoAskQuestion(int qIndex)
        {
            if (!IsOnDuty) { PushDispatch("Dispatch: Clock in first.", 2500); return; }

            Ped p = FindNearestSuspect();
            if (p == null) { PushDispatch("Dispatch: No suspect nearby.", 2500); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;
            RollDownWindow(p);

            SuspectProfile prof = GetOrCreateProfile(p);
            questionResponse = prof.Name + ": \"" + GetSuspectReply(prof, qIndex) + "\"";
            questionResponseUntil = Game.GameTime + 6500;
        }

        string GetSuspectReply(SuspectProfile prof, int q)
        {
            string[][] replies =
            {
                new[] { "Sorry officer, I think my taillight is out.", "Just heading home from work.", "No sir, nothing in the car.", "No sir, I haven't had a drink." },
                new[] { "I... did I roll a stop sign?", "Uh, just driving around. I'm lost.", "N-no, why are you asking?", "Maybe one beer earlier, that's all." },
                new[] { "You tell me! This is profiling!", "None of your business where I'm going.", "I don't answer that without a lawyer.", "I had a drink, so what?" },
                new[] { "You'll never prove anything.", "Somewhere far away from you.", "Got something in the glovebox. Wanna look?", "I ain't saying nothing else." }
            };
            return replies[prof.Archetype][q];
        }

        // ---------- order out, frisk, cuff ----------

        void OrderOutOfVehicle(Ped p)
        {
            if (p.IsInVehicle())
            {
                Vehicle veh = p.CurrentVehicle;
                if (veh != null && veh.Exists())
                {
                    veh.IsPositionFrozen = false;
                    Function.Call(Hash.TASK_LEAVE_VEHICLE, p.Handle, veh.Handle, 256);
                }
            }
        }

        // Places the suspect in front of the officer, facing them.
        void PlaceSuspectInFront(Ped p)
        {
            Ped player = Game.Player.Character;
            Vector3 spot = player.Position + player.ForwardVector * 1.35f;
            World.GetGroundHeight(spot, out float gh);
            if (gh > 0f) spot.Z = gh;
            p.Position = spot;
            p.Heading = player.Heading + 180f;
        }

        void DoFrisk()
        {
            if (!IsOnDuty) { PushDispatch("Dispatch: Clock in first.", 2500); return; }

            Ped p = FindNearestSuspect();
            if (p == null) { PushDispatch("Dispatch: No suspect nearby.", 2500); return; }
            if (cuffedPed == p) { PushDispatch("Dispatch: Subject already cuffed.", 2500); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;
            OrderOutOfVehicle(p);

            SuspectProfile prof = GetOrCreateProfile(p);
            PushDispatch("Dispatch: " + Callsign + " ordering " + prof.Name + " out.", 2500);

            // Wait for the animation file, then play the pat-down.
            RequestAnim("mp_arrest_paired", () =>
            {
                if (!p.Exists()) return;
                Ped player = Game.Player.Character;
                Function.Call(Hash.CLEAR_PED_TASKS, p.Handle);
                Function.Call(Hash.CLEAR_PED_TASKS, player.Handle);
                PlaceSuspectInFront(p);

                Function.Call(Hash.TASK_PLAY_ANIM, p.Handle, "mp_arrest_paired", "criminal_persp_handcuff_front_0",
                    8.0f, -8.0f, 2800, 0, 0.0f, false, false, false);
                Function.Call(Hash.TASK_PLAY_ANIM, player.Handle, "mp_arrest_paired", "cop_persp_handcuff_front_0",
                    8.0f, -8.0f, 2800, 0, 0.0f, false, false, false);

                friskedPed = p;
                friskBanner = prof.Wanted ? "FRISK COMPLETE: CONTRABAND FOUND" : "FRISK COMPLETE: No weapons found.";
                friskBannerUntil = Game.GameTime + 5500;
                PushDispatch("Dispatch: " + Callsign + " frisking " + prof.Name + ".", 4000);
            });
        }

        void DoCuff()
        {
            if (!IsOnDuty) { PushDispatch("Dispatch: Clock in first.", 2500); return; }

            Ped p = FindNearestSuspect();
            if (p == null) { PushDispatch("Dispatch: No suspect nearby.", 2500); return; }

            activePed = p;
            p.IsPersistent = true;
            p.BlockPermanentEvents = true;
            OrderOutOfVehicle(p);

            SuspectProfile prof = GetOrCreateProfile(p);

            RequestAnim("mp_arrest_paired", () =>
            {
                if (!p.Exists()) return;
                Ped player = Game.Player.Character;
                Function.Call(Hash.CLEAR_PED_TASKS, p.Handle);
                Function.Call(Hash.CLEAR_PED_TASKS, player.Handle);
                PlaceSuspectInFront(p);
                Function.Call(Hash.SET_ENABLE_HANDCUFFS, p.Handle, true);

                Function.Call(Hash.TASK_PLAY_ANIM, p.Handle, "mp_arrest_paired", "criminal_persp_handcuff_back_0",
                    8.0f, -8.0f, 2800, 0, 0.0f, false, false, false);
                Function.Call(Hash.TASK_PLAY_ANIM, player.Handle, "mp_arrest_paired", "cop_persp_handcuff_back_0",
                    8.0f, -8.0f, 2800, 0, 0.0f, false, false, false);

                cuffedPed = p;
                cuffIdleSet = false;
                cuffAnimAppliedAt = Game.GameTime;
                Xp += 40;
                Cash += 350;
                OfficerStatus = "Suspect in Custody";
                SaveDuty();
                PushDispatch("Dispatch: " + Callsign + " arresting " + prof.Name + ". +40 XP, +$350.", 4500);
            });
        }

        // Loops the hands-behind-back idle once the cuff animation has finished.
        void UpdateCuffedAnimState()
        {
            if (cuffedPed == null || !cuffedPed.Exists() || cuffedPed.IsDead || cuffIdleSet) return;
            if (Game.GameTime - cuffAnimAppliedAt < 2900) return;

            cuffIdleSet = true;
            Function.Call(Hash.TASK_PLAY_ANIM, cuffedPed.Handle, "mp_arresting", "idle",
                8.0f, -8.0f, -1, 1, 0.0f, false, false, false);
        }

        void DoRelease()
        {
            Ped target = (cuffedPed != null && cuffedPed.Exists()) ? cuffedPed : activePed;
            if (target != null && target.Exists())
            {
                Function.Call(Hash.SET_ENABLE_HANDCUFFS, target.Handle, false);
                Function.Call(Hash.CLEAR_PED_TASKS, target.Handle);
                target.BlockPermanentEvents = false;
                target.MarkAsNoLongerNeeded();
            }
            if (activeVehicle != null && activeVehicle.Exists())
            {
                activeVehicle.IsPositionFrozen = false;
                Function.Call(Hash.SET_VEHICLE_ENGINE_ON, activeVehicle.Handle, true, true, false);
                activeVehicle.MarkAsNoLongerNeeded();
            }
            ClearSceneState();
            OfficerStatus = "In Service";
            PushDispatch("Dispatch: Subject released.", 3000);
        }

        void ClearSceneState()
        {
            activePed = null;
            cuffedPed = null;
            friskedPed = null;
            cuffIdleSet = false;
            activeVehicle = null;
            stopVehicle = null;
            stopInProgress = false;
            idLines = null;
            questionResponseUntil = 0;
            friskBannerUntil = 0;
            pendingAnim = null;
        }

        // ---------- E prompt (walk up and press E) ----------

        // Finds the nearest thing to act on: a stopped driver, or a person on foot.
        void UpdateInteractionPrompt()
        {
            promptPed = null;
            promptText = "";
            promptIsDriver = false;

            Ped player = Game.Player.Character;
            if (player == null || !player.Exists() || player.IsInVehicle()) return;

            // Stopped driver: E asks for ID.
            if (stopVehicle != null && stopVehicle.Exists() && stopVehicle.Driver != null
                && stopVehicle.Driver.Exists() && !stopVehicle.Driver.IsDead
                && player.Position.DistanceTo(stopVehicle.Position) < 5f)
            {
                promptPed = stopVehicle.Driver;
                promptIsDriver = true;
                promptText = "E: Ask for driver ID";
                return;
            }

            // Person on foot: E frisks, or cuffs after a frisk.
            Ped[] peds = World.GetNearbyPeds(player.Position, 2.5f);
            foreach (Ped p in peds)
            {
                if (p == null || !p.Exists() || p.IsDead || p == player) continue;
                if (IsBackupOfficer(p) || p.IsInVehicle()) continue;

                promptPed = p;
                promptText = (friskedPed == p) ? "E: Cuff" : "E: Frisk";
                return;
            }
        }

        void HandleInteractionKey()
        {
            if (!IsOnDuty || promptPed == null) return;
            if (!Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, KeyE)) return;

            activePed = promptPed;
            if (promptIsDriver)
            {
                DoAskDocument(0);
            }
            else if (friskedPed == promptPed)
            {
                DoCuff();
            }
            else
            {
                DoFrisk();
            }
        }

        // ---------- tick ----------

        void OnTick(object sender, EventArgs e)
        {
            try
            {
                pool.Process();
                ProcessPendingAnim();

                if (IsOnDuty)
                {
                    EnsureStationBlip(false);
                    if (Function.Call<int>(Hash.GET_PLAYER_WANTED_LEVEL, Game.Player.Handle) > 0)
                        Function.Call(Hash.SET_PLAYER_WANTED_LEVEL, Game.Player.Handle, 0, false);
                    CheckHornTrafficStop();
                    UpdateInteractionPrompt();
                    HandleInteractionKey();
                }
                else
                {
                    EnsureStationBlip(true);
                    DrawStationHint();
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
                DrawIdPopup();
                DrawPromptHint();
                DrawSubtitleOverlays();
            }
            catch (Exception ex)
            {
                Say("PatrolBackup tick error: " + ex.Message);
            }
        }

        void CheckHornTrafficStop()
        {
            Ped player = Game.Player.Character;
            if (player == null || !player.Exists() || !player.IsInVehicle() || stopInProgress)
            {
                hornHoldStart = 0;
                return;
            }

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

        void DrawStationHint()
        {
            Ped player = Game.Player.Character;
            if (player == null || !player.Exists()) return;

            if (player.Position.DistanceTo(StationPos) <= StationClockInRadius)
            {
                DrawRect(0.5f, 0.89f, 0.34f, 0.045f, 10, 16, 28, 205);
                DrawTextCentered("MISSION ROW PD - Tap F10 -> Clock In", 0.5f, 0.878f, 0.32f, 255, 215, 90, 255);
            }
        }

        void DrawPromptHint()
        {
            if (promptPed == null || string.IsNullOrEmpty(promptText)) return;
            DrawRect(0.5f, 0.93f, 0.30f, 0.04f, 10, 16, 28, 210);
            DrawTextCentered(promptText, 0.5f, 0.918f, 0.30f, 255, 240, 190, 255);
        }

        bool Update(Unit u)
        {
            int now = Game.GameTime;

            switch (u.State)
            {
                case UnitState.EnRoute:
                    float dist = u.Car.Position.DistanceTo(u.ParkSpot);
                    if (dist < 18f && u.Car.Speed < 3f)
                    {
                        u.Car.IsSirenActive = false;
                        Function.Call(Hash.SET_VEHICLE_ENGINE_ON, u.Car.Handle, false, true, false);
                        Function.Call(Hash.TASK_LEAVE_VEHICLE, u.Officer.Handle, u.Car.Handle, 0);
                        u.State = UnitState.Arrived;
                        u.StateStart = now;
                    }
                    else if (now - u.StateStart > EnRouteTimeoutMs)
                    {
                        u.Officer.Position = u.ParkSpot;
                        u.State = UnitState.Arrived;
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
                        u.State = UnitState.OnScene;
                        u.StateStart = now;
                    }
                    break;

                case UnitState.OnScene:
                    if (!u.Guarding && (u.Officer.Position.DistanceTo(u.Post) < 2.2f || now - u.StateStart > 10000))
                    {
                        u.Officer.Task.GuardCurrentPosition();
                        u.Guarding = true;
                    }
                    break;

                case UnitState.Leaving:
                    if (now - u.StateStart > LeaveTimeoutMs) return true;
                    if (!u.WanderSet)
                    {
                        if (u.Officer.IsInVehicle(u.Car))
                        {
                            u.Car.IsSirenActive = false;
                            Function.Call(Hash.SET_VEHICLE_ENGINE_ON, u.Car.Handle, true, true, false);
                            Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, u.Officer.Handle, u.Car.Handle, 12f, 786603);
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

        // ---------- HUD ----------

        void PushDispatch(string msg, int durationMs)
        {
            dispatchMessage = msg;
            dispatchMessageUntil = Game.GameTime + durationMs;
        }

        void DrawDispatchHud()
        {
            if (!IsOnDuty) return;

            float x = 0.018f, y = 0.60f, w = 0.25f, h = 0.175f;
            DrawRect(x + w / 2f, y + h / 2f, w, h, 45, 72, 115, 220);
            DrawRect(x + w / 2f, y + h / 2f, w - 0.005f, h - 0.007f, 11, 16, 26, 225);
            DrawRect(x + 0.005f, y + h / 2f, 0.005f, h - 0.008f, 25, 90, 200, 245);

            DrawTextWrapped("DISPATCH", x + 0.065f, y + 0.010f, 0.35f, 0.14f, 255, 255, 255, 255);
            DrawTextWrapped("BLUELINE CAD  •  Officer Status", x + 0.065f, y + 0.032f, 0.23f, 0.15f, 165, 190, 225, 235);

            bool priority = OfficerStatus == "Priority Response" || OfficerStatus == "Traffic Stop";
            DrawTextWrapped("CALLSIGN: " + Callsign, x + 0.014f, y + 0.062f, 0.29f, 0.22f, 240, 245, 255, 255);
            DrawTextWrapped("STATUS: " + OfficerStatus, x + 0.029f, y + 0.082f, 0.27f, 0.21f,
                priority ? 255 : 175, priority ? 85 : 235, priority ? 85 : 195, 255);

            if (!string.IsNullOrEmpty(dispatchMessage) && Game.GameTime < dispatchMessageUntil)
            {
                DrawRect(x + w / 2f, y + 0.134f, w - 0.020f, 0.044f, 18, 28, 46, 180);
                DrawTextWrapped(dispatchMessage, x + 0.014f, y + 0.118f, 0.23f, 0.22f, 230, 240, 255, 255);
            }
        }

        void DrawShiftHud()
        {
            if (!IsOnDuty) return;

            float rx = 0.845f, ry = 0.055f, rw = 0.142f, rh = 0.105f;
            DrawRect(rx + rw / 2f, ry + rh / 2f, rw, rh, 12, 18, 28, 210);
            DrawTextWrapped("$" + Cash, rx + 0.012f, ry + 0.006f, 0.34f, 0.08f, 255, 255, 255, 255);
            DrawTextWrapped("Bank $" + Bank, rx + 0.072f, ry + 0.012f, 0.22f, 0.07f, 175, 205, 235, 245);
            DrawTextWrapped("★ " + Rank, rx + 0.012f, ry + 0.034f, 0.28f, 0.08f, 110, 190, 255, 255);
            DrawTextWrapped(DateTime.Now.ToString("HH:mm"), rx + 0.012f, ry + 0.058f, 0.26f, 0.08f, 220, 230, 240, 245);

            float ox = 0.650f, oy = 0.055f, ow = 0.185f, oh = 0.042f;
            bool done = TrafficStopsDone >= TrafficStopGoal;
            DrawRect(ox + ow / 2f, oy + oh / 2f, ow, oh, 12, 18, 28, 205);
            DrawTextWrapped("SHIFT OBJECTIVE", ox + 0.008f, oy + 0.004f, 0.20f, 0.17f, 165, 195, 230, 240);
            DrawTextWrapped("Perform " + TrafficStopGoal + " traffic stops  " + Math.Min(TrafficStopsDone, TrafficStopGoal) + "/" + TrafficStopGoal,
                ox + 0.008f, oy + 0.020f, 0.23f, 0.17f, done ? 110 : 255, done ? 230 : 235, done ? 130 : 160, 255);
        }

        // Plain-text ID popup, shown above the dispatch box.
        void DrawIdPopup()
        {
            if (idLines == null || Game.GameTime >= idUntil) return;

            float x = 0.018f, y = 0.36f, w = 0.30f;
            float h = 0.030f + idLines.Length * 0.026f;

            DrawRect(x + w / 2f, y + h / 2f, w, h, 244, 246, 248, 240);
            DrawRect(x + w / 2f, y + 0.003f, w, 0.006f, 35, 75, 145, 255);

            for (int i = 0; i < idLines.Length; i++)
            {
                float ty = y + 0.014f + i * 0.026f;
                int r = 15, g = 25, b = 45;
                if (i == 0) { r = 20; g = 32; b = 58; }
                if (idLines[i].Contains("SUSPENDED") || idLines[i].Contains("CONTRABAND")) { r = 185; g = 30; b = 35; }
                if (idLines[i].Contains("VALID") || idLines[i].Contains("ACTIVE")) { r = 25; g = 125; b = 60; }
                DrawTextWrapped(idLines[i], x + 0.010f, ty, 0.25f, 0.28f, r, g, b, 255);
            }
        }

        void DrawSubtitleOverlays()
        {
            if (!string.IsNullOrEmpty(questionResponse) && Game.GameTime < questionResponseUntil)
            {
                DrawRect(0.5f, 0.80f, 0.46f, 0.045f, 14, 20, 32, 220);
                DrawTextCentered(questionResponse, 0.5f, 0.785f, 0.30f, 255, 240, 190, 255);
            }
            if (!string.IsNullOrEmpty(friskBanner) && Game.GameTime < friskBannerUntil)
            {
                DrawRect(0.5f, 0.74f, 0.36f, 0.040f, 15, 22, 34, 225);
                DrawTextCentered(friskBanner, 0.5f, 0.728f, 0.28f, 255, 225, 140, 255);
            }
        }

        // ---------- drawing helpers ----------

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
            Function.Call(Hash.SET_TEXT_CENTRE, true);
            Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text);
            Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, x, y, 0);
            Function.Call(Hash.SET_TEXT_CENTRE, false);
        }

        // ---------- helpers ----------

        void ApplyCopStatusSafe(bool on)
        {
            ApplyCopStatus(on);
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
