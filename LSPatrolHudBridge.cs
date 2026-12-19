using System;
using System.Runtime.InteropServices;
using GTA;
using GTA.Native;

public class LSPatrolHudBridge : Script
{
    [DllImport("user32.dll", CharSet = CharSet.Ansi)]
    private static extern IntPtr FindWindowA(string lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool PostMessageA(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_KEYUP = 0x0101;
    private const int VK_BACK = 0x08;
    private const int VK_RETURN = 0x0D;
    private const int VK_LEFT = 0x25;
    private const int VK_UP = 0x26;
    private const int VK_RIGHT = 0x27;
    private const int VK_DOWN = 0x28;

    public LSPatrolHudBridge()
    {
        Tick += OnTick;
    }

    private void SendKey(int vk)
    {
        try
        {
            IntPtr hwnd = FindWindowA("grcWindow", null);
            if (hwnd != IntPtr.Zero)
            {
                PostMessageA(hwnd, WM_KEYDOWN, (IntPtr)vk, IntPtr.Zero);
                PostMessageA(hwnd, WM_KEYUP, (IntPtr)vk, IntPtr.Zero);
            }
        }
        catch { }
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
