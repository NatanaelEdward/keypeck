using System.Collections.Concurrent;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class WindowsKeyboardLayout : IKeyboardLayout
{
    private const int MaxCachedLayouts = 64;
    private const uint MapVkToChar = 2;
    private const uint DeadKeyFlag = 0x80000000;

    private static readonly ConcurrentDictionary<long, WindowsKeyboardLayout> Cache = new();

    private readonly IntPtr _hkl;
    private readonly char[] _charactersByVirtualKey = new char[256];

    private WindowsKeyboardLayout(IntPtr hkl)
    {
        _hkl = hkl;
        for (var virtualKey = 0; virtualKey < _charactersByVirtualKey.Length; virtualKey++)
        {
            var mapped = NativeMethods.MapVirtualKeyExW((uint)virtualKey, MapVkToChar, hkl);
            if (mapped != 0 && (mapped & DeadKeyFlag) == 0)
            {
                var character = (char)(mapped & 0xFFFF);
                // MapVirtualKeyEx maps letter virtual keys to their uppercase code unit.
                if (character is >= 'A' and <= 'Z')
                {
                    character = (char)(character | 0x20);
                }

                if (character != '\0')
                {
                    _charactersByVirtualKey[virtualKey] = character;
                }
            }
        }

        ProducesLatinLetters = TryResolveCharacter('a', out var aKey, out _)
            && TryCharacterFromVirtualKey(aKey, out var mappedA)
            && char.ToLowerInvariant(mappedA) is >= 'a' and <= 'z';
    }

    public static IKeyboardLayout UsFallback => UsKeyboardLayout.Instance;

    public bool ProducesLatinLetters { get; }

    public static IKeyboardLayout ForHkl(IntPtr hkl)
    {
        if (hkl == IntPtr.Zero)
        {
            return UsFallback;
        }

        var key = hkl.ToInt64();
        if (Cache.TryGetValue(key, out var layout))
        {
            return layout;
        }

        if (Cache.Count >= MaxCachedLayouts)
        {
            Cache.Clear();
        }

        try
        {
            return Cache.GetOrAdd(key, static cacheKey => new WindowsKeyboardLayout(new IntPtr(cacheKey)));
        }
        catch
        {
            return UsFallback;
        }
    }

    public static IKeyboardLayout ForThread(uint threadId)
    {
        try
        {
            return ForHkl(NativeMethods.GetKeyboardLayout(threadId));
        }
        catch
        {
            return UsFallback;
        }
    }

    public static IKeyboardLayout ForWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return UsFallback;
        }

        try
        {
            var threadId = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
            return threadId != 0 ? ForThread(threadId) : UsFallback;
        }
        catch
        {
            return UsFallback;
        }
    }

    public bool TryResolveCharacter(char character, out int virtualKey, out bool requiresShift)
    {
        virtualKey = 0;
        requiresShift = false;
        short scan;
        try
        {
            scan = NativeMethods.VkKeyScanExW(character, _hkl);
        }
        catch
        {
            return false;
        }

        if (scan < 0)
        {
            return false;
        }

        var shiftState = (scan >> 8) & 0xFF;
        var vk = scan & 0xFF;
        // AltGr/Ctrl+Alt chords are not the same as Alt; only Shift can be required here.
        if (vk == 0 || (shiftState & 0x06) != 0)
        {
            return false;
        }

        virtualKey = vk;
        requiresShift = (shiftState & 0x01) != 0;
        return true;
    }

    public bool TryResolveNamedKey(string name, out int virtualKey) =>
        UsKeyboardLayout.Instance.TryResolveNamedKey(name, out virtualKey);

    public bool TryCharacterFromVirtualKey(int virtualKey, out char character)
    {
        if ((uint)virtualKey < (uint)_charactersByVirtualKey.Length
            && _charactersByVirtualKey[virtualKey] != '\0')
        {
            character = _charactersByVirtualKey[virtualKey];
            return true;
        }

        character = '\0';
        return false;
    }
}
