using System.Reflection;
using System.Runtime.InteropServices;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck.Windows.Tests;

[Collection("Desktop")]
public sealed class InputRoutingTests
{
    private static readonly MethodInfo HandleMethod =
        typeof(KeyboardHook).GetMethod("Handle", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("KeyboardHook.Handle not found");

    private static IntPtr Send(KeyboardHook hook, int vk, bool down, bool repeat = false)
    {
        var info = new NativeMethods.KBDLLHOOKSTRUCT
        {
            vkCode = (uint)vk,
            flags = repeat ? 1u : 0u,
        };
        var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.KBDLLHOOKSTRUCT>());
        try
        {
            Marshal.StructureToPtr(info, pointer, false);
            var message = new IntPtr(down ? NativeMethods.WM_KEYDOWN : NativeMethods.WM_KEYUP);
            return (IntPtr)HandleMethod.Invoke(hook, new object[] { message, pointer })!;
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static KeyboardHook CreateHook(
        ContextDecision decision,
        OverlayMode overlay = OverlayMode.None,
        Func<bool>? typingGuard = null)
    {
        return new KeyboardHook
        {
            IsPaused = () => false,
            IsOverlayMode = () => overlay,
            ShouldPassShortcutKeys = typingGuard ?? (static () => false),
            ShouldPassUnconditionalShortcut = static () => false,
            ShiftFEnabled = () => true,
            AltSemicolonEnabled = () => true,
            GetContextDecision = _ => decision,
            GetKeymap = () => Keymap.UsDefault,
            GetSettings = () => new AppSettings(),
        };
    }

    [Fact]
    public void ShiftF_RoutesThroughHookStateMachineAndRaisesShiftFEvent()
    {
        using var hook = CreateHook(new ContextDecision(ContextAction.AllowAll, ContextReason.None, true));
        var triggerCount = 0;
        hook.ShiftFTriggered += _ => triggerCount++;

        Send(hook, VirtualKeys.LShift, down: true);
        var f = Send(hook, VirtualKeys.F, down: true);
        Send(hook, VirtualKeys.F, down: false);
        Send(hook, VirtualKeys.LShift, down: false);

        Assert.Equal(1, triggerCount);
        Assert.Equal(new IntPtr(1), f);
    }

    [Fact]
    public void PerAppSkip_GuardedShiftFTypesThroughAndUnguardedAltSemicolonBlocks()
    {
        var skip = new ContextDecision(ContextAction.AutoPaused, ContextReason.PerAppSkip, false);
        using var hook = CreateHook(skip);
        var triggers = 0;
        var blocked = new List<ContextReason>();
        hook.ShiftFTriggered += _ => triggers++;
        hook.ContextBlocked += reason => blocked.Add(reason);

        Send(hook, VirtualKeys.LShift, down: true);
        var f = Send(hook, VirtualKeys.F, down: true);
        Send(hook, VirtualKeys.F, down: false);
        Send(hook, VirtualKeys.LShift, down: false);

        Assert.Equal(0, triggers);
        Assert.Empty(blocked);
        Assert.NotEqual(new IntPtr(1), f);

        Send(hook, VirtualKeys.LAlt, down: true);
        var semicolon = Send(hook, VirtualKeys.SemicolonUs, down: true);
        Send(hook, VirtualKeys.SemicolonUs, down: false);
        Send(hook, VirtualKeys.LAlt, down: false);

        Assert.Equal(new IntPtr(1), semicolon);
        Assert.Equal(new[] { ContextReason.PerAppSkip }, blocked);
        Assert.Equal(0, triggers);
    }

    [Fact]
    public void OverlayCtrlC_PassesThroughAndCancelsWithoutTriggeringClick()
    {
        using var hook = CreateHook(
            new ContextDecision(ContextAction.AllowAll, ContextReason.None, true),
            overlay: OverlayMode.Hints);
        var cancels = 0;
        hook.CancelRequested += () => cancels++;

        Send(hook, VirtualKeys.LCtrl, down: true);
        var c = Send(hook, 0x43, down: true);
        Send(hook, 0x43, down: false);
        Send(hook, VirtualKeys.LCtrl, down: false);

        Assert.NotEqual(new IntPtr(1), c);
        Assert.Equal(1, cancels);
    }
}
