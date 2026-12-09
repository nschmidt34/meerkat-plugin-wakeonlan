using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Meerkat.Plugins.WakeOnLan.Programs;

/// <summary>
/// Starts a program with CreateProcess, which unlike <see cref="System.Diagnostics.Process"/> can send its output
/// to a file without a shell and without a pipe to Meerkat. So a program that shuts several machines down goes
/// on to its end when Meerkat quits, instead of failing on its next line of output. The program runs without a
/// window, in a job of its own, so that ending it ends what it started. The same as <see cref="LinuxSpawn"/>
/// does with posix_spawn.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsSpawn
{
    private const string Kernel = "kernel32.dll";

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareAll = 0x7;
    private const uint CreateNew = 1;
    private const uint OpenExisting = 3;
    private const uint NormalFile = 0x80;
    private const uint Suspended = 0x4;
    private const uint UnicodeEnvironment = 0x400;
    private const uint ExtendedStartupInfo = 0x80000;
    private const uint NoWindow = 0x08000000;
    private const uint NewProcessGroup = 0x200;
    private const int UseStandardHandles = 0x100;
    private const int HandleList = 0x00020002;
    private const uint Infinite = 0xFFFFFFFF;

    // What the program ends with where it is ended from here; as taskkill leaves it.
    private const uint Ended = 1;

    private static readonly IntPtr InvalidHandle = new(-1);

    /// <summary>
    /// Starts <paramref name="file"/> with no input and both its outputs written to <paramref name="outputFile"/>,
    /// which must not exist yet. The task yields the exit code, or -1 where that cannot be known. The action ends
    /// the program and what it started.
    /// </summary>
    /// <exception cref="Win32Exception">The program could not be started.</exception>
    public static (Task<int> Exit, Action End) Start(
        string file,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string> environment,
        string workingDirectory,
        string outputFile)
    {
        var security = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), InheritHandle = 1 };
        var output = CreateFile(outputFile, GenericWrite, ShareAll, ref security, CreateNew, NormalFile, IntPtr.Zero);
        if (output == InvalidHandle)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        var input = IntPtr.Zero;
        var job = IntPtr.Zero;
        var attributes = IntPtr.Zero;
        var inherited = IntPtr.Zero;
        var commandLine = IntPtr.Zero;
        var variables = IntPtr.Zero;
        try
        {
            input = CreateFile("NUL", GenericRead, ShareAll, ref security, OpenExisting, 0, IntPtr.Zero);
            if (input == InvalidHandle)
            {
                input = IntPtr.Zero;
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            // Only these two handles go to the program: nothing else Meerkat holds open is passed on.
            inherited = Marshal.AllocHGlobal(IntPtr.Size * 2);
            Marshal.WriteIntPtr(inherited, 0, input);
            Marshal.WriteIntPtr(inherited, IntPtr.Size, output);
            attributes = AttributeList(inherited, IntPtr.Size * 2);

            var info = new StartupInfoEx
            {
                StartupInfo = new StartupInfo
                {
                    Size = Marshal.SizeOf<StartupInfoEx>(),
                    Flags = UseStandardHandles,
                    StandardInput = input,
                    StandardOutput = output,
                    StandardError = output,
                },
                AttributeList = attributes,
            };
            commandLine = Marshal.StringToHGlobalUni(WindowsCommandLine.Build(file, arguments.Skip(1)));
            variables = Marshal.StringToHGlobalUni(WindowsCommandLine.EnvironmentBlock(environment));

            // Suspended until it is in its job, so that nothing it starts first escapes the job.
            if (!CreateProcess(file, commandLine, IntPtr.Zero, IntPtr.Zero, true, Suspended | UnicodeEnvironment | ExtendedStartupInfo | NoWindow | NewProcessGroup, variables, workingDirectory, ref info, out var process))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            job = CreateJobObject(IntPtr.Zero, null);
            var inJob = job != IntPtr.Zero && AssignProcessToJobObject(job, process.Process);
            if (!inJob && job != IntPtr.Zero)
            {
                CloseHandle(job);
                job = IntPtr.Zero;
            }

            _ = ResumeThread(process.Thread);
            CloseHandle(process.Thread);
            return Follow(process.Process, job);
        }
        finally
        {
            // The program has its own copies; Meerkat reads the output by its name.
            CloseHandle(output);
            if (input != IntPtr.Zero)
            {
                CloseHandle(input);
            }

            if (attributes != IntPtr.Zero)
            {
                DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
            }

            Marshal.FreeHGlobal(inherited);
            Marshal.FreeHGlobal(commandLine);
            Marshal.FreeHGlobal(variables);
        }
    }

    private static IntPtr AttributeList(IntPtr handles, int size)
    {
        var needed = IntPtr.Zero;

        // Fails on purpose: it only says how much room the list takes.
        _ = InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref needed);
        var list = Marshal.AllocHGlobal(needed);
        if (!InitializeProcThreadAttributeList(list, 1, 0, ref needed))
        {
            var error = Marshal.GetLastWin32Error();
            Marshal.FreeHGlobal(list);
            throw new Win32Exception(error);
        }

        if (!UpdateProcThreadAttribute(list, 0, new IntPtr(HandleList), handles, new IntPtr(size), IntPtr.Zero, IntPtr.Zero))
        {
            var error = Marshal.GetLastWin32Error();
            DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            throw new Win32Exception(error);
        }

        return list;
    }

    // A thread per program: it may run for many minutes, and there are only ever a few.
    private static (Task<int> Exit, Action End) Follow(IntPtr process, IntPtr job)
    {
        var exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new object();
        var isOver = false;
        new Thread(() =>
        {
            _ = WaitForSingleObject(process, Infinite);
            var code = GetExitCodeProcess(process, out var status) ? unchecked((int)status) : -1;
            lock (gate)
            {
                isOver = true;
                CloseHandle(process);
                if (job != IntPtr.Zero)
                {
                    CloseHandle(job);
                }
            }

            exit.SetResult(code);
        })
        {
            IsBackground = true,
            Name = "Wake-on-LAN program",
        }.Start();

        return (exit.Task, () =>
        {
            lock (gate)
            {
                if (isOver)
                {
                    return;
                }

                // The job holds all the program started; without one, only the program itself can be ended.
                _ = job != IntPtr.Zero ? TerminateJobObject(job, Ended) : TerminateProcess(process, Ended);
            }
        });
    }

#pragma warning disable CS0649 // Fields the structures of Windows have, left as they are.
    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        public int InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X;
        public int Y;
        public int XSize;
        public int YSize;
        public int XCountChars;
        public int YCountChars;
        public int FillAttribute;
        public int Flags;
        public short ShowWindow;
        public short Reserved2;
        public IntPtr Reserved3;
        public IntPtr StandardInput;
        public IntPtr StandardOutput;
        public IntPtr StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public IntPtr AttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }
#pragma warning restore CS0649

    [DllImport(Kernel, EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr CreateFile(
        string fileName, uint access, uint share, ref SecurityAttributes security, uint disposition, uint flags, IntPtr template);

    [DllImport(Kernel, EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcess(
        string applicationName,
        IntPtr commandLine,
        IntPtr processAttributes,
        IntPtr threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
        uint flags,
        IntPtr environment,
        string currentDirectory,
        ref StartupInfoEx startupInfo,
        out ProcessInformation processInformation);

    [DllImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

    [DllImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateProcThreadAttribute(
        IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previousValue, IntPtr returnSize);

    [DllImport(Kernel)]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport(Kernel, EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

    [DllImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(IntPtr job, uint exitCode);

    [DllImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport(Kernel, SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);

    [DllImport(Kernel, SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

    [DllImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
