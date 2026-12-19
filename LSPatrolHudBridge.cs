using System;
using System.Runtime.InteropServices;
using GTA;
using GTA.Native;

public class LSPatrolHudBridge : Script
{
    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const byte VK_BACK = 0x08;
    private const byte VK_RETURN = 0x0D;
    private const byte VK_LEFT = 0x25;
    private const byte VK_UP = 0x26;
    private const byte VK_RIGHT = 0x27;
    private const byte VK_DOWN = 0x28;

    public LSPatrolHudBridge()
    {
        Tick += OnTick;
    }

    private void SendKey(byte vk)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    private void OnTick(object sender, EventArgs e)
    {
        if (Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, 172)) SendKey(VK_UP);
        if (Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, 173)) SendKey(VK_DOWN);
        if (Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, 174)) SendKey(VK_LEFT);
        if (Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, 175)) SendKey(VK_RIGHT);
        if (Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, 176)) SendKey(VK_RETURN);
        if (Function.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, 0, 177)) SendKey(VK_BACK);
    }
}
