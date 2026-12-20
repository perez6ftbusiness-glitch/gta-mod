using System;
using System.Drawing;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using LemonUI;
using LemonUI.Menus;

public class LSPatrolEnhancement : Script
{
    private ObjectPool pool = new ObjectPool();
    private NativeMenu mainMenu = new NativeMenu("LSPD CAD", "DEPARTMENT & PATROL");
    private NativeMenu deptMenu = new NativeMenu("DEPARTMENTS", "SELECT AGENCY");
    private NativeMenu carMenu = new NativeMenu("GARAGE", "SPAWN PATROL UNIT");

    private bool onDuty = false, holstered = true, torchOn = false;
    private string agency = "LSPD", callsign = "1-LINCOLN-12", status = "10-7 OFF DUTY";
    private int shiftXP = 0, tapTimer = 0, tapCount = 0;
    private uint dutyPistol = 0x5EF9FEC4;
    private Vehicle cruiser = null;

    private readonly Vector3 mrpdDesk = new Vector3(441.2f, -981.9f, 30.7f);
    private readonly Vector3 mrpdArmory = new Vector3(452.3f, -980.1f, 30.7f);
    private readonly Vector3 mrpdGarage = new Vector3(446.8f, -1018.5f, 28.6f);
    private readonly int[] allStationDoors = {
        631614199, -1320876379, 185711165, -2023754432,
        -1033001619, 1557126584, -1437850419, 749848321,
        -1156020871, -1033001619, 1145337974, -844496820
    };
    public LSPatrolEnhancement()
    {
        SetupMenus();
        Tick += OnTick;
        KeyDown += OnKeyDown;
    }

    private void RadioDispatch(string title, string msg, string reportName)
    {
        Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Start_Squelch", "CB_RADIO_SFX", true);
        if (!string.IsNullOrEmpty(reportName))
            Function.Call(Hash.PLAY_POLICE_REPORT, reportName, 0.0f);
        Notification.PostTicker("~b~[" + title + "]~s~ " + msg, true);
    }

    private void SetupMenus()
    {
        pool.Add(mainMenu);
        pool.Add(deptMenu);
        pool.Add(carMenu);

        var itemDuty = new NativeItem("Clock In / Clock Out (10-41 / 10-7)", "Toggle active patrol duty and load duty belt.");
        itemDuty.Activated += (s, e) => ToggleDuty();
        mainMenu.Add(itemDuty);

        var itemTeleport = new NativeItem("Warp to Mission Row Station Desk", "Teleport inside unlocked MRPD lobby & offices.");
        itemTeleport.Activated += (s, e) =>
        {
            Game.Player.Character.Position = mrpdDesk;
            RadioDispatch("DISPATCH", "Arrived at Mission Row Station.", "");
        };
        mainMenu.Add(itemTeleport);

        mainMenu.AddSubMenu(deptMenu);
        mainMenu.AddSubMenu(carMenu);

        AddDept("LSPD (City Police)", "LSPD", "1-ADAM-12", PedHash.Cop01SMY);
        AddDept("LSSD (Blaine County Sheriff)", "LSSD", "2-DAVID-20", PedHash.Sheriff01SMY);
        AddDept("SAHP (Highway Patrol)", "SAHP", "3-HENRY-08", PedHash.Hwaycop01SMY);
        AddDept("NOOSE / SWAT Tactical", "SWAT", "4-KING-01", PedHash.Swat01SMY);

        AddCruiser("LSPD Patrol Cruiser", VehicleHash.Police);
        AddCruiser("LSPD Buffalo Interceptor", VehicleHash.Police2);
        AddCruiser("LSPD Torrence Interceptor", VehicleHash.Police3);
        AddCruiser("Unmarked Detective Cruiser", VehicleHash.Police4);
        AddCruiser("Sheriff Cruiser", VehicleHash.Sheriff);
        AddCruiser("Sheriff SUV", VehicleHash.Sheriff2);
        AddCruiser("SAHP Police Bike", VehicleHash.Policeb);
        AddCruiser("SWAT Riot BearCat", VehicleHash.Riot);
    }

    private void AddDept(string label, string code, string unit, PedHash model)
    {
        var item = new NativeItem(label, "Switch agency, uniform, and CAD callsign.");
        item.Activated += (s, e) =>
        {
            agency = code;
            callsign = unit;
            Game.Player.ChangeModel(new Model(model));
            if (onDuty) EquipGear();
            RadioDispatch("CAD UPDATE", "Unit " + callsign + " assigned to " + agency + ".", "");
        };
        deptMenu.Add(item);
    }

    private void AddCruiser(string label, VehicleHash hash)
    {
        var item = new NativeItem(label, "Spawn patrol vehicle in MRPD garage or curbside.");
        item.Activated += (s, e) =>
        {
            if (cruiser != null && cruiser.Exists()) cruiser.Delete();
            Ped me = Game.Player.Character;
            Vector3 pos = (me.Position.DistanceTo(mrpdDesk) < 40f) ? mrpdGarage : me.GetOffsetPosition(new Vector3(0f, 5.5f, 0f));
            cruiser = World.CreateVehicle(new Model(hash), pos, me.Heading);
            if (cruiser != null && cruiser.Exists())
            {
                cruiser.PlaceOnGround();
                cruiser.IsPersistent = true;
                me.SetIntoVehicle(cruiser, VehicleSeat.Driver);
                RadioDispatch("GARAGE", label + " deployed for " + callsign + ".", "");
            }
        };
        carMenu.Add(item);
    }
    private void EquipGear()
    {
        Ped me = Game.Player.Character;
        me.Armor = 100;
        Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, me.Handle, true);
        Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x678B81B1, 1, false, false);
        Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x8BB05FD7, 1, false, false);
        Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x3656C8C1, 100, false, false);
        Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, dutyPistol, 120, false, false);
        if (agency == "SWAT")
            Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x83BF0278, 240, false, true);
        Function.Call(Hash.SET_CURRENT_PED_WEAPON, me.Handle, 0xA2719263, true);
        holstered = true;
    }

    private void ToggleDuty()
    {
        onDuty = !onDuty;
        if (onDuty)
        {
            status = "10-8 ON PATROL";
            Game.MaxWantedLevel = 0;
            Game.Player.WantedLevel = 0;
            EquipGear();
            RadioDispatch("DISPATCH", callsign + " showing 10-41 and 10-8. Have a safe shift.", "SCRIPTED_SCANNER_REPORT_A_01");
        }
        else
        {
            status = "10-7 OFF DUTY";
            Game.MaxWantedLevel = 5;
            Function.Call(Hash.REMOVE_ALL_PED_WEAPONS, Game.Player.Character.Handle, true);
            RadioDispatch("DISPATCH", callsign + " showing 10-42 off duty.", "");
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.F10) mainMenu.Visible = !mainMenu.Visible;
    }

    private void OnTick(object sender, EventArgs e)
    {
        pool.Process();
        Ped me = Game.Player.Character;
        if (me == null || !me.Exists()) return;

        if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 244))
            mainMenu.Visible = !mainMenu.Visible;

        Function.Call(Hash.REQUEST_IPL, "v_int_40");
        foreach (int dh in allStationDoors)
            Function.Call(Hash.SET_STATE_OF_CLOSEST_DOOR_OF_TYPE, dh, me.Position.X, me.Position.Y, me.Position.Z, false, 0f, false);

        if (onDuty)
        {
            Game.Player.WantedLevel = 0;
            var cad = new TextElement("~b~[" + agency + " | " + callsign + "]~s~ " + status + " | ~g~XP: " + shiftXP,
                new PointF(Screen.Width - 20f, 38f), 0.34f, Color.White, GTA.UI.Font.ChaletLondon, Alignment.Right);
            cad.Outline = true;
            cad.Draw();
        }

        if (me.Position.DistanceTo(mrpdDesk) < 25f)
        {
            World.DrawMarker(MarkerType.VerticalCylinder, mrpdDesk - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.2f, 1.2f, 0.8f), Color.FromArgb(150, 30, 144, 255));
            World.DrawMarker(MarkerType.VerticalCylinder, mrpdArmory - new Vector3(0, 0, 1f), Vector3.Zero, Vector3.Zero, new Vector3(1.2f, 1.2f, 0.8f), Color.FromArgb(150, 255, 165, 0));
            if (me.Position.DistanceTo(mrpdDesk) < 1.6f)
            {
                Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to Clock In/Out or open ~b~Police CAD~s~.");
                if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51)) ToggleDuty();
            }
            if (me.Position.DistanceTo(mrpdArmory) < 1.6f && onDuty)
            {
                Screen.ShowHelpTextThisFrame("Press ~INPUT_CONTEXT~ (E) to restock ~y~Armory Gear & Carbine Rifle~s~.");
                if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 51))
                {
                    EquipGear();
                    Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x83BF0278, 240, false, false);
                    RadioDispatch("ARMORY", "Duty belt, armor, and Carbine Rifle signed out.", "");
                }
            }
        }

        if (!me.IsInVehicle() && onDuty)
        {
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 36))
            {
                tapCount = (Math.Sign(tapTimer - Game.GameTime) == 1) ? tapCount + 1 : 1;
                tapTimer = Game.GameTime + 420;
                if (tapCount == 2)
                {
                    tapCount = 0;
                    Function.Call(Hash.REQUEST_ANIM_DICT, "reaction@intimidation@cop@unarmed");
                    me.Task.PlayAnimation("reaction@intimidation@cop@unarmed", "intro", 8f, 650, AnimationFlags.UpperBodyOnly);
                    uint cur = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, me.Handle);
                    holstered = (cur != 0xA2719263);
                    Function.Call(Hash.SET_CURRENT_PED_WEAPON, me.Handle, holstered ? 0xA2719263 : dutyPistol, true);
                }
            }
            if (Function.Call< bool >(Hash.IS_CONTROL_JUST_PRESSED, 0, 47))
            {
                torchOn = !torchOn;
                uint w = Function.Call< uint >(Hash.GET_SELECTED_PED_WEAPON, me.Handle);
                if (w == 0xA2719263) Function.Call(Hash.GIVE_WEAPON_TO_PED, me.Handle, 0x8BB05FD7, 1, false, true);
                else Function.Call(Hash.GIVE_WEAPON_COMPONENT_TO_PED, me.Handle, w, 0x359B7AAE);
            }
            if (torchOn) Function.Call((Hash)0x988DB6FE9B3AC000, me.Handle, true);
        }
    }
}
