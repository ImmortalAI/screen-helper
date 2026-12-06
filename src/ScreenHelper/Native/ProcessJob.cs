using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ScreenHelper.Native;

internal sealed class ProcessJob : IDisposable
{
    private readonly SafeFileHandle _handle;

    public ProcessJob()
    {
        _handle = NativeMethods.CreateJobObject(IntPtr.Zero, null);
        if (_handle.IsInvalid)
            throw new Win32Exception();

        var limits = new NativeMethods.JobObjectExtendedLimitInformation();
        limits.Basic.LimitFlags = NativeMethods.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (!NativeMethods.SetInformationJobObject(_handle, NativeMethods.JobObjectExtendedLimitInformationClass,
                in limits, (uint)Marshal.SizeOf<NativeMethods.JobObjectExtendedLimitInformation>()))
        {
            var failure = new Win32Exception();
            _handle.Dispose();
            throw failure;
        }
    }

    public void Add(SafeProcessHandle process)
    {
        if (!NativeMethods.AssignProcessToJobObject(_handle, process))
            throw new Win32Exception();
    }

    public void Terminate()
    {
        if (!NativeMethods.TerminateJobObject(_handle, 1))
            throw new Win32Exception();
    }

    public void Dispose() => _handle.Dispose();
}
