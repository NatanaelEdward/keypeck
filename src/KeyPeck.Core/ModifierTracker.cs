namespace KeyPeck.Core;

public static class VirtualKeys
{
    public const int LShift = 0xA0;
    public const int RShift = 0xA1;
    public const int Shift = 0x10;
    public const int LCtrl = 0xA2;
    public const int RCtrl = 0xA3;
    public const int Ctrl = 0x11;
    public const int LAlt = 0xA4;
    public const int RAlt = 0xA5;
    public const int Alt = 0x12;
    public const int LWin = 0x5B;
    public const int RWin = 0x5C;
    public const int Escape = 0x1B;
    public const int Tab = 0x09;
    public const int Back = 0x08;
    public const int F12 = 0x7B;
    public const int SemicolonUs = 0xBA;
    public const int F = 0x46;
    public const int G = 0x47;
    public const int H = 0x48;
    public const int I = 0x49;
    public const int J = 0x4A;
    public const int K = 0x4B;
    public const int L = 0x4C;
    public const int R = 0x52;
    public const int Left = 0x25;
    public const int Up = 0x26;
    public const int Right = 0x27;
    public const int Down = 0x28;
    public const int Return = 0x0D;
    public const int Space = 0x20;
}

[Flags]
public enum ModifierKeys
{
    None = 0,
    Shift = 1,
    Ctrl = 2,
    Alt = 4,
    Win = 8,
    AltGr = 16,
}

public sealed class ModifierTracker
{
    private bool _lShift;
    private bool _rShift;
    private bool _shift;
    private bool _lCtrl;
    private bool _rCtrl;
    private bool _ctrl;
    private bool _lAlt;
    private bool _rAlt;
    private bool _alt;
    private bool _lWin;
    private bool _rWin;

    public ModifierKeys Current
    {
        get
        {
            var keys = ModifierKeys.None;
            if (_lShift || _rShift || _shift)
            {
                keys |= ModifierKeys.Shift;
            }

            var ctrl = _lCtrl || _rCtrl || _ctrl;
            if (_rAlt && ctrl)
            {
                keys |= ModifierKeys.AltGr;
            }
            else
            {
                if (ctrl)
                {
                    keys |= ModifierKeys.Ctrl;
                }

                if (_lAlt || _rAlt || _alt)
                {
                    keys |= ModifierKeys.Alt;
                }
            }

            if (_lWin || _rWin)
            {
                keys |= ModifierKeys.Win;
            }

            return keys;
        }
    }

    public void OnKey(int virtualKey, bool isDown)
    {
        switch (virtualKey)
        {
            case VirtualKeys.LShift: _lShift = isDown; break;
            case VirtualKeys.RShift: _rShift = isDown; break;
            case VirtualKeys.Shift: _shift = isDown; break;
            case VirtualKeys.LCtrl: _lCtrl = isDown; break;
            case VirtualKeys.RCtrl: _rCtrl = isDown; break;
            case VirtualKeys.Ctrl: _ctrl = isDown; break;
            case VirtualKeys.LAlt: _lAlt = isDown; break;
            case VirtualKeys.RAlt: _rAlt = isDown; break;
            case VirtualKeys.Alt: _alt = isDown; break;
            case VirtualKeys.LWin: _lWin = isDown; break;
            case VirtualKeys.RWin: _rWin = isDown; break;
        }
    }

    public void Reset()
    {
        _lShift = false;
        _rShift = false;
        _shift = false;
        _lCtrl = false;
        _rCtrl = false;
        _ctrl = false;
        _lAlt = false;
        _rAlt = false;
        _alt = false;
        _lWin = false;
        _rWin = false;
    }
}
