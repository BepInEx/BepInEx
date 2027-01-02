using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace BepInEx.Unity.IL2CPP.Hook;

/// <summary>
///     A native entry point that sends calls made by the thread that created it to a detour, and calls made by any
///     other thread straight to the original function. It only jumps, so it leaves no frame on the stack.
/// </summary>
/// <remarks>
///     On Linux, a C++ exception cannot be unwound through the frames of a managed detour: the process is terminated.
///     IL2CPP stops its background threads with such an exception, so they must not start inside a managed detour.
/// </remarks>
internal sealed unsafe class CurrentThreadFilter
{
    private const int ProtRead = 1, ProtWrite = 2, ProtExec = 4;
    private const int MapPrivateAnonymous = 0x22;

    private readonly nint* data;

    private CurrentThreadFilter(nint entryPoint, nint* data)
    {
        EntryPoint = entryPoint;
        this.data = data;
    }

    public nint EntryPoint { get; }

    public static bool IsSupported => OperatingSystem.IsLinux() &&
                                      RuntimeInformation.ProcessArchitecture == Architecture.X64;

    /// <summary>
    ///     The memory is never freed: another thread may be about to run it, even once the detour is removed.
    ///     <see cref="SetOriginal" /> must be called before the entry point is used.
    /// </summary>
    public static CurrentThreadFilter Create(nint detour)
    {
        var pageSize = Environment.SystemPageSize;
        var code = mmap(0, (nuint)(2 * pageSize), ProtRead | ProtWrite, MapPrivateAnonymous, -1, 0);
        if (code == -1)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        // The page after the code: [0] thread, [1] detour, [2] original
        var data = (nint*)(code + pageSize);
        // pthread_self is the value at fs:0 on x86-64, with glibc and with musl
        data[0] = pthread_self();
        data[1] = detour;

        var writer = new Span<byte>((void*)code, pageSize);
        // mov rax, fs:[0]
        new byte[] { 0x64, 0x48, 0x8B, 0x04, 0x25, 0, 0, 0, 0 }.CopyTo(writer);
        // cmp rax, [rip + thread]
        new byte[] { 0x48, 0x3B, 0x05 }.CopyTo(writer[9..]);
        BitConverter.TryWriteBytes(writer[12..], pageSize - 16);
        // jne +6
        new byte[] { 0x75, 0x06 }.CopyTo(writer[16..]);
        // jmp [rip + detour]
        new byte[] { 0xFF, 0x25 }.CopyTo(writer[18..]);
        BitConverter.TryWriteBytes(writer[20..], pageSize + sizeof(nint) - 24);
        // jmp [rip + original]
        new byte[] { 0xFF, 0x25 }.CopyTo(writer[24..]);
        BitConverter.TryWriteBytes(writer[26..], pageSize + 2 * sizeof(nint) - 30);

        if (mprotect(code, (nuint)pageSize, ProtRead | ProtExec) != 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        return new CurrentThreadFilter(code, data);
    }

    public void SetOriginal(nint original) => data[2] = original;

    [DllImport("libc", SetLastError = true)]
    private static extern nint mmap(nint address, nuint length, int protection, int flags, int fd, nint offset);

    [DllImport("libc", SetLastError = true)]
    private static extern int mprotect(nint address, nuint length, int protection);

    [DllImport("libc")]
    private static extern nint pthread_self();
}
