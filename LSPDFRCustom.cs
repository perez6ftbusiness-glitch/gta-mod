using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace LSPDFRCustom
{
    // ---------- MENU SYSTEM ----------
    public class MenuItem
    {
        public string Label;
        public Action OnSelect;
        public MenuItem(string label, Action onSelect) { Label = label; OnSelect = onSelect; }
    }

    public class MenuPage
    {
        public string Title;
        public List<MenuItem> Items = new List<MenuItem>();
        public MenuPage(string title) { Title = title; }
        public void Add(string label, Action onSelect) { Items.Add(new MenuItem(label, onSelect)); }
    }

    public class MenuSystem
    {
        public bool Visible;
        private readonly List<MenuPage> Pages = new List<MenuPage>();
        private int CurrentPage = 0;
        private int SelectedIndex = 0;

        public MenuSystem()
        {
            var dashboard = new MenuPage("Dashboard");
            dashboard.Add("Go On Duty", () => Main.Instance.Duty.ToggleDuty());
            dashboard.Add("Go Off Duty", () => Main.Instance.Duty.SetDuty(false));
            Pages.Add(dashboard);

            var records = new MenuPage("Records");
            records.Add("Ped Lookup", () => Main.Instance.Alpr.ShowPedLookup());
            records.Add("Vehicle Lookup", () => Main.Instance.Alpr.ShowVehicleLookup());
            Pages.Add(records);

            var patrol = new MenuPage("Patrol");
            patrol.Add("Traffic Stop", () => Main.Instance.TrafficStop.StartStop());
            patrol.Add("Call Backup", () => Main.Instance.Backup.ShowBackupMenu());
            patrol.Add("Spike Strip", () => Main.Instance.TrafficControl.PlaceSpikeStrip());
            patrol.Add("Reports", () => Main.Instance.Reports.ShowReports());
            Pages.Add(patrol);

            var system = new MenuPage("System");
            system.Add("Settings (not implemented)", () => { });
            Pages.Add(system);
        }

        public void Toggle() { Visible = !Visible; }

        public void AddPage(MenuPage page)
        {
            Pages.Add(page);
            CurrentPage = Pages.Count - 1;
            SelectedIndex = 0;
            Visible = true;
        }

        public void HandleKey(Keys key)
        {
            if (!Visible) return;
            switch (key)
            {
                case Keys.Up:
                    SelectedIndex--;
                    if (SelectedIndex < 0) SelectedIndex = Pages[CurrentPage].Items.Count - 1;
                    break;
                case Keys.Down:
                    SelectedIndex++;
                    if (SelectedIndex >= Pages[CurrentPage].Items.Count) SelectedIndex = 0;
                    break;
                case Keys.Left:
                    CurrentPage--;
                    if (CurrentPage < 0) CurrentPage = Pages.Count - 1;
                    SelectedIndex = 0;
                    break;
                case Keys.Right:
                    CurrentPage++;
                    if (CurrentPage >= Pages.Count) CurrentPage = 0;
                    SelectedIndex = 0;
                    break;
                case Keys.Enter:
                    if (Pages[CurrentPage].Items.Count > 0)
                        Pages[CurrentPage].Items[SelectedIndex].OnSelect?.Invoke();
                    break;
                case Keys.Escape:
                    Visible = false;
                    break;
            }
        }

        public void Draw()
        {
            if (!Visible) return;
            float sw = Game.ScreenResolution.X;
            float sh = Game.ScreenResolution.Y;

            GraphicsHelper.DrawRect(0, 0, sw, sh, Color.FromArgb(200, 15, 15, 20));
            float sidebarW = sw * 0.22f;
            GraphicsHelper.DrawRect(0, 0, sidebarW, sh, Color.FromArgb(230, 25, 25, 35));
            GraphicsHelper.DrawText("LSPDFR Custom", 20, 40, 0.5f, Color.White, 1);
            GraphicsHelper.DrawText("MDT", 20, 70, 0.4f, Color.Cyan, 1);

            float y = 120;
            for (int i = 0; i < Pages.Count; i++)
            {
                Color c = i == CurrentPage ? Color.Cyan : Color.LightGray;
                GraphicsHelper.DrawText(Pages[i].Title, 30, y, 0.35f, c, 1);
                y += 30;
            }

            float mainX = sidebarW + 20;
            float mainY = 40;
            GraphicsHelper.DrawText(Pages[CurrentPage].Title, mainX, mainY, 0.6f, Color.White, 1);
            mainY += 50;

            int cols = 3;
            float btnW = (sw - mainX - 60) / cols;
            float btnH = 45;
            float gap = 10;

            for (int i = 0; i < Pages[CurrentPage].Items.Count; i++)
            {
                int col = i % cols;
                int row = i / cols;
                float bx = mainX + col * (btnW + gap);
                float by = mainY + row * (btnH + gap);

                Color bg = i == SelectedIndex ? Color.FromArgb(80, 120, 255) : Color.FromArgb(40, 40, 55);
                GraphicsHelper.DrawRect(bx, by, btnW, btnH, bg);
                GraphicsHelper.DrawText(Pages[CurrentPage].Items[i].Label, bx + 10, by + 12, 0.3f, Color.White, 1);
            }

            GraphicsHelper.DrawText("F5: Toggle menu | F6: Duty | Esc: Close", 20, sh - 30, 0.25f, Color.Gray, 1);
        }
    }

    public static class GraphicsHelper
    {
        public static void DrawRect(float x, float y, float width, float height, Color color)
        {
            Function.Call(Hash.DRAW_RECT, x + width / 2, y + height / 2, width, height, color.ToArgb());
        }

        public static void DrawText(string text, float x, float y, float scale, Color color, int font = 0)
        {
            Function.Call(Hash.SET_TEXT_FONT, font);
            Function.Call(Hash.SET_TEXT_SCALE, scale, scale);
            Function.Call(Hash.SET_TEXT_COLOUR, color.R, color.G, color.B, color.A);
            Function.Call(Hash.SET_TEXT_CENTRE, false);
            Function.Call(Hash.SET_TEXT_OUTLINE, true);
            Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text);
            Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, x, y, 0);
        }

        public static void Notify(string message)
        {
            Notification.Show(message);
        }

        public static string GetPlate(Vehicle v)
        {
            return Function.Call<string>(Hash.GET_VEHICLE_NUMBER_PLATE_TEXT, v);
        }
    }

    // ---------- DUTY MANAGER ----------
    public class DutyManager
    {
        public bool OnDuty { get; private set; }

        public void ToggleDuty()
        {
            OnDuty = !OnDuty;
            GraphicsHelper.Notify($"~b~LSPDFR Custom: ~s~{(OnDuty ? "On Duty" : "Off Duty")}");
        }

        public void SetDuty(bool on)
        {
            OnDuty = on;
            GraphicsHelper.Notify($"~b~LSPDFR Custom: ~s~{(OnDuty ? "On Duty" : "Off Duty")}");
        }

        public void Tick() { }
    }

    // ---------- TRAFFIC STOP ----------
    public class TrafficStop
    {
        private Main mod;
        private Vehicle targetVehicle;

        public TrafficStop(Main mod) { this.mod = mod; }

        public void StartStop()
        {
            if (!mod.Duty.OnDuty) { GraphicsHelper.Notify("~r~Go on duty first."); return; }

            Vehicle nearest = null;
            foreach (var v in World.GetNearbyVehicles(Game.Player.Character.Position, 25f))
            {
                if (v == Game.Player.Character.CurrentVehicle) continue;
                Vector3 toV = v.Position - Game.Player.Character.Position;
                if (Vector3.Dot(Game.Player.Character.ForwardVector, toV) > 0)
                {
                    nearest = v;
                    break;
                }
            }

            if (nearest == null) { GraphicsHelper.Notify("~r~No vehicle ahead."); return; }

            targetVehicle = nearest;
            Ped driver = nearest.Driver;
            if (driver == null) return;

            Function.Call(Hash.SET_VEHICLE_INDICATOR_LIGHTS, nearest, 0, true);
            Vector3 parkPos = nearest.Position + nearest.RightVector * 5f;
            Function.Call(Hash.TASK_VEHICLE_PARK, driver, nearest, parkPos.X, parkPos.Y, parkPos.Z, 0, 1.0f, 1, true);

            GraphicsHelper.Notify("~b~Traffic stop initiated.");

            var page = new MenuPage("Traffic Stop");
            page.Add("Check Plate", () => CheckPlate());
            page.Add("Warning", () => AddReport("Warning"));
            page.Add("Citation", () => AddReport("Citation"));
            page.Add("Arrest", () => AddReport("Arrest"));
            page.Add("Search Vehicle", () => SearchVehicle());
            mod.Menu.AddPage(page);
        }

        public void Tick() { }

        public void CheckPlate()
        {
            if (targetVehicle == null || !targetVehicle.Exists()) return;
            string plate = GraphicsHelper.GetPlate(targetVehicle);
            GraphicsHelper.Notify($"~b~Plate: ~s~{plate} ~b~Status: ~g~Clean");
        }

        private void AddReport(string type)
        {
            if (targetVehicle == null) return;
            mod.Reports.AddReport(type, GraphicsHelper.GetPlate(targetVehicle), "N/A");
            GraphicsHelper.Notify($"~g~{type} recorded.");
        }

        private void SearchVehicle()
        {
            if (targetVehicle == null) return;
            GraphicsHelper.Notify("~b~Vehicle searched.");
        }
    }

    // ---------- BACKUP SPAWNER ----------
    public class BackupSpawner
    {
        private Main mod;
        public BackupSpawner(Main mod) { this.mod = mod; }

        public void ShowBackupMenu()
        {
            var page = new MenuPage("Backup");
            page.Add("Local Patrol", () => SpawnUnit("police", "s_m_y_cop_01"));
            page.Add("State Patrol", () => SpawnUnit("police2", "s_m_y_hwaycop_01"));
            page.Add("K9 Unit", () => SpawnUnit("police", "s_m_y_cop_01"));
            page.Add("Air Unit", () => SpawnHelicopter());
            page.Add("SWAT", () => SpawnUnit("riot", "s_m_y_swat_01"));
            page.Add("EMS", () => SpawnUnit("ambulance", "s_m_y_ambulance_01"));
            page.Add("Fire", () => SpawnUnit("firetruk", "s_m_y_fireman_01"));
            page.Add("Transport", () => SpawnUnit("pbus", "s_m_y_cop_01"));
            mod.Menu.AddPage(page);
        }

        private void SpawnUnit(string vehicleModel, string pedModel)
        {
            Vector3 pos = Game.Player.Character.Position + Game.Player.Character.ForwardVector * 12f;
            Model vModel = new Model(vehicleModel);
            vModel.Request(1000);
            if (!vModel.IsLoaded) { GraphicsHelper.Notify("~r~Failed to load vehicle model."); return; }
            Vehicle v = World.CreateVehicle(vModel, pos);
            vModel.MarkAsNoLongerNeeded();
            if (v == null) return;

            Model pModel = new Model(pedModel);
            pModel.Request(1000);
            if (!pModel.IsLoaded) { GraphicsHelper.Notify("~r~Failed to load ped model."); return; }
            Ped cop = v.CreatePedOnSeat(VehicleSeat.Driver, pModel);
            pModel.MarkAsNoLongerNeeded();
            if (cop != null) cop.Task.Wait(5000);
            GraphicsHelper.Notify($"~b~{vehicleModel} backup dispatched.");
        }

        private void SpawnHelicopter()
        {
            Vector3 pos = Game.Player.Character.Position + new Vector3(0, 0, 80f);
            Model model = new Model("polmav");
            model.Request(1000);
            if (!model.IsLoaded) { GraphicsHelper.Notify("~r~Failed to load helicopter model."); return; }
            Vehicle heli = World.CreateVehicle(model, pos);
            model.MarkAsNoLongerNeeded();
            if (heli != null) heli.PlaceOnGround();
            GraphicsHelper.Notify("~b~Air support dispatched.");
        }
    }

    // ---------- REPORTS ----------
    public class Reports
    {
        private string filePath;

        public Reports()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            filePath = Path.Combine(baseDir, "LSPDFRCustom_reports.txt");
            if (!File.Exists(filePath)) File.WriteAllText(filePath, "");
        }

        public void AddReport(string type, string plate, string name)
        {
            string line = $"{DateTime.Now:yyyy-MM-dd HH:mm} | {type} | Plate:{plate} | Name:{name}";
            File.AppendAllText(filePath, line + Environment.NewLine);
        }

        public void ShowReports()
        {
            var page = new MenuPage("Reports");
            if (File.Exists(filePath))
            {
                string[] lines = File.ReadAllLines(filePath);
                int count = Math.Min(lines.Length, 8);
                for (int i = lines.Length - count; i < lines.Length; i++)
                    if (i >= 0) page.Add(lines[i], () => { });
            }
            else page.Add("No reports found", () => { });
            Main.Instance.Menu.AddPage(page);
        }
    }

    // ---------- PARTNER PED ----------
    public class Partner
    {
        private Main mod;
        private Ped partner;
        public Partner(Main mod) { this.mod = mod; }

        public void SpawnPartner()
        {
            if (partner != null && partner.Exists()) return;
            Model model = new Model("s_m_y_cop_01");
            model.Request(1000);
            if (!model.IsLoaded) return;

            Vector3 pos = Game.Player.Character.Position + Game.Player.Character.ForwardVector * 2f;
            partner = World.CreatePed(model, pos);
            model.MarkAsNoLongerNeeded();
            if (partner == null) return;
            partner.RelationshipGroup = Game.Player.Character.RelationshipGroup;
            partner.Task.FollowToOffsetFromEntity(Game.Player.Character, new Vector3(0, -1.5f, 0), 1.0f, -1);
            GraphicsHelper.Notify("~b~Partner spawned.");
        }

        public void Tick()
        {
            if (partner == null || !partner.Exists()) return;
            if (Game.Player.Character.IsInVehicle())
            {
                Vehicle v = Game.Player.Character.CurrentVehicle;
                if (partner.IsInVehicle(v)) return;
                partner.Task.EnterVehicle(v, VehicleSeat.Passenger);
            }
        }
    }

    // ---------- TRAFFIC CONTROL ----------
    public class TrafficControl
    {
        private Main mod;
        private List<Prop> spikes = new List<Prop>();
        public TrafficControl(Main mod) { this.mod = mod; }

        public void PlaceSpikeStrip()
        {
            Vector3 pos = Game.Player.Character.Position + Game.Player.Character.ForwardVector * 5f;
            Model model = new Model("prop_roadcone02a");
            model.Request(1000);
            if (!model.IsLoaded) { GraphicsHelper.Notify("~r~Spike strip model not found."); return; }
            Prop prop = World.CreateProp(model, pos, false, true);
            model.MarkAsNoLongerNeeded();
            if (prop != null) spikes.Add(prop);
            GraphicsHelper.Notify("~b~Spike strip placed.");
        }

        public void Tick()
        {
            foreach (var spike in spikes)
            {
                if (!spike.Exists()) continue;
                foreach (var v in World.GetNearbyVehicles(spike.Position, 4f))
                {
                    if (v == Game.Player.Character.CurrentVehicle) continue;
                    for (int i = 0; i < 4; i++)
                        Function.Call(Hash.SET_VEHICLE_TYRE_BURST, v, i, true, 1.0f);
                }
            }
        }
    }

    // ---------- ALPR ----------
    public class ALPR
    {
        private Main mod;
        public ALPR(Main mod) { this.mod = mod; }

        public void ShowPedLookup()
        {
            var page = new MenuPage("Ped Lookup");
            page.Add("Scan nearest ped", () =>
            {
                Ped target = null;
                foreach (var p in World.GetNearbyPeds(Game.Player.Character.Position, 10f))
                {
                    if (p == Game.Player.Character) continue;
                    target = p; break;
                }
                if (target == null) { GraphicsHelper.Notify("~r~No ped found."); return; }
                GraphicsHelper.Notify($"~b~Ped found: ~s~{target.Model.Name} ~b~Wanted: ~g~No");
            });
            mod.Menu.AddPage(page);
        }

        public void ShowVehicleLookup()
        {
            var page = new MenuPage("Vehicle Lookup");
            page.Add("Scan nearest vehicle", () =>
            {
                Vehicle target = null;
                foreach (var v in World.GetNearbyVehicles(Game.Player.Character.Position, 20f))
                {
                    target = v;
                    break;
                }
                if (target == null) { GraphicsHelper.Notify("~r~No vehicle found."); return; }
                GraphicsHelper.Notify($"~b~Plate: ~s~{GraphicsHelper.GetPlate(target)} ~b~Status: ~g~Clean");
            });
            mod.Menu.AddPage(page);
        }
    }

    // ---------- CALLOUT SYSTEM ----------
    public class CalloutSystem
    {
        private Main mod;
        private DateTime nextCallout = DateTime.Now.AddMinutes(2);
        public CalloutSystem(Main mod) { this.mod = mod; }

        public void Tick()
        {
            if (DateTime.Now > nextCallout)
            {
                nextCallout = DateTime.Now.AddMinutes(3);
                TriggerCallout();
            }
        }

        private void TriggerCallout()
        {
            Vector3 pos = Game.Player.Character.Position + new Vector3(100, 100, 0);
            Blip b = World.CreateBlip(pos);
            b.Sprite = (BlipSprite)1;
            b.Color = BlipColor.Red;
            b.Name = "10-10: Bank Robbery";
            b.IsShortRange = false;
            GraphicsHelper.Notify("~r~10-10: Bank robbery reported.");
        }
    }

    // ---------- MAIN SCRIPT CLASS ----------
    public class Main : Script
    {
        public static Main Instance;
        public MenuSystem Menu;
        public DutyManager Duty;
        public TrafficStop TrafficStop;
        public BackupSpawner Backup;
        public Reports Reports;
        public Partner Partner;
        public TrafficControl TrafficControl;
        public ALPR Alpr;
        public CalloutSystem Callouts;

        public Main()
        {
            Instance = this;
            Menu = new MenuSystem();
            Duty = new DutyManager();
            TrafficStop = new TrafficStop(this);
            Backup = new BackupSpawner(this);
            Reports = new Reports();
            Partner = new Partner(this);
            TrafficControl = new TrafficControl(this);
            Alpr = new ALPR(this);
            Callouts = new CalloutSystem(this);

            Tick += OnTick;
            KeyDown += OnKeyDown;
        }

        private void OnTick(object sender, EventArgs e)
        {
            Duty.Tick();
            TrafficStop.Tick();
            Partner.Tick();
            TrafficControl.Tick();
            Callouts.Tick();
            Menu.Draw();
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F5) { Menu.Toggle(); }
            else if (e.KeyCode == Keys.F6) { Duty.ToggleDuty(); }
            else if (Menu.Visible) { Menu.HandleKey(e.KeyCode); }
        }
    }
}
