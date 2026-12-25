"""Starts a program, and everything it starts, on a Windows desktop of its own.

A program in batch mode shows no window, yet its hidden one can still become the foreground window and take the
keyboard from the person at the machine. A window on another desktop cannot. Child processes inherit the desktop.

    process = desktop_process.Process([program, argument, ...])
    code = process.wait(timeout)    # raises subprocess.TimeoutExpired, as subprocess.Popen does
    process.release()               # after a normal end: what the program left running stays running

Output, environment, working directory and priority are inherited as with subprocess.Popen(arguments). Until
release() is called, the program and its descendants end when the process that started them ends, however it ends.
Windows only. DesktopError means the desktop could not be made and nothing was started.
"""
import ctypes
import subprocess
import time
from ctypes import wintypes

NAME = 'Yu5h1Agent'
GENERIC_ALL = 0x10000000
CREATE_SUSPENDED = 0x4
WAIT_TIMEOUT = 0x102
WAIT_SLICE_SECONDS = 0.2
EXTENDED_LIMIT_INFORMATION = 9
LIMIT_BREAKAWAY_OK = 0x800
LIMIT_KILL_ON_JOB_CLOSE = 0x2000


class DesktopError(OSError):
    """The separate desktop could not be made."""


class Startup(ctypes.Structure):
    _fields_ = [('cb', wintypes.DWORD), ('reserved', wintypes.LPWSTR), ('desktop', wintypes.LPWSTR),
                ('title', wintypes.LPWSTR), ('x', wintypes.DWORD), ('y', wintypes.DWORD), ('width', wintypes.DWORD),
                ('height', wintypes.DWORD), ('columns', wintypes.DWORD), ('rows', wintypes.DWORD),
                ('fill', wintypes.DWORD), ('flags', wintypes.DWORD), ('show', wintypes.WORD),
                ('reserved_size', wintypes.WORD), ('reserved_data', ctypes.c_void_p), ('input', wintypes.HANDLE),
                ('output', wintypes.HANDLE), ('error', wintypes.HANDLE)]


class Started(ctypes.Structure):
    _fields_ = [('process', wintypes.HANDLE), ('thread', wintypes.HANDLE), ('pid', wintypes.DWORD),
                ('thread_id', wintypes.DWORD)]


class BasicLimits(ctypes.Structure):
    _fields_ = [('process_time', wintypes.LARGE_INTEGER), ('job_time', wintypes.LARGE_INTEGER),
                ('flags', wintypes.DWORD), ('minimum_set', ctypes.c_size_t), ('maximum_set', ctypes.c_size_t),
                ('active_processes', wintypes.DWORD), ('affinity', ctypes.c_size_t), ('priority', wintypes.DWORD),
                ('scheduling', wintypes.DWORD)]


class ExtendedLimits(ctypes.Structure):
    _fields_ = [('basic', BasicLimits), ('io', ctypes.c_ulonglong * 6), ('process_memory', ctypes.c_size_t),
                ('job_memory', ctypes.c_size_t), ('peak_process_memory', ctypes.c_size_t),
                ('peak_job_memory', ctypes.c_size_t)]


user32 = ctypes.WinDLL('user32', use_last_error=True)
kernel32 = ctypes.WinDLL('kernel32', use_last_error=True)


def _declare(function, result, *arguments):
    function.restype, function.argtypes = result, arguments


_declare(user32.CreateDesktopW, wintypes.HANDLE, wintypes.LPCWSTR, wintypes.LPCWSTR, ctypes.c_void_p,
         wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p)
_declare(kernel32.CreateProcessW, wintypes.BOOL, wintypes.LPCWSTR, wintypes.LPWSTR, ctypes.c_void_p, ctypes.c_void_p,
         wintypes.BOOL, wintypes.DWORD, ctypes.c_void_p, wintypes.LPCWSTR, ctypes.POINTER(Startup),
         ctypes.POINTER(Started))
_declare(kernel32.CreateJobObjectW, wintypes.HANDLE, ctypes.c_void_p, wintypes.LPCWSTR)
_declare(kernel32.SetInformationJobObject, wintypes.BOOL, wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p,
         wintypes.DWORD)
_declare(kernel32.AssignProcessToJobObject, wintypes.BOOL, wintypes.HANDLE, wintypes.HANDLE)
_declare(kernel32.ResumeThread, wintypes.DWORD, wintypes.HANDLE)
_declare(kernel32.WaitForSingleObject, wintypes.DWORD, wintypes.HANDLE, wintypes.DWORD)
_declare(kernel32.GetExitCodeProcess, wintypes.BOOL, wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD))
_declare(kernel32.TerminateProcess, wintypes.BOOL, wintypes.HANDLE, wintypes.UINT)
_declare(kernel32.CloseHandle, wintypes.BOOL, wintypes.HANDLE)

_desktop = None


def _open_desktop():
    """The name of the desktop, made on first use and held for as long as this process runs."""
    global _desktop
    _desktop = _desktop or user32.CreateDesktopW(NAME, None, None, 0, GENERIC_ALL, None)
    if not _desktop:
        error = ctypes.WinError(ctypes.get_last_error())
        raise DesktopError(f'cannot make the desktop "{NAME}": {error.strerror}')
    return NAME


def _limit(job, flags):
    limits = ExtendedLimits()
    limits.basic.flags = flags
    if not kernel32.SetInformationJobObject(job, EXTENDED_LIMIT_INFORMATION, ctypes.byref(limits),
                                            ctypes.sizeof(limits)):
        raise ctypes.WinError(ctypes.get_last_error())


class Process:
    """The part of subprocess.Popen an agent tool uses, for a program started on the separate desktop."""

    def __init__(self, arguments, cwd=None, creationflags=0):
        startup, started = Startup(cb=ctypes.sizeof(Startup), desktop=_open_desktop()), Started()
        line = ctypes.create_unicode_buffer(subprocess.list2cmdline(arguments))
        self._job = kernel32.CreateJobObjectW(None, None)
        if not self._job:
            raise ctypes.WinError(ctypes.get_last_error())
        _limit(self._job, LIMIT_KILL_ON_JOB_CLOSE | LIMIT_BREAKAWAY_OK)
        if not kernel32.CreateProcessW(None, line, None, None, False, creationflags | CREATE_SUSPENDED, None, cwd,
                                       ctypes.byref(startup), ctypes.byref(started)):
            raise ctypes.WinError(ctypes.get_last_error())
        try:
            if not kernel32.AssignProcessToJobObject(self._job, started.process):
                error = ctypes.WinError(ctypes.get_last_error())
                kernel32.TerminateProcess(started.process, 1)
                raise error
            kernel32.ResumeThread(started.thread)
        finally:
            kernel32.CloseHandle(started.thread)
        self.pid, self._process = started.pid, started.process

    def poll(self):
        """The exit code, or None while the program is running."""
        if kernel32.WaitForSingleObject(self._process, 0) == WAIT_TIMEOUT:
            return None
        code = wintypes.DWORD()
        kernel32.GetExitCodeProcess(self._process, ctypes.byref(code))
        return code.value

    def wait(self, timeout=None):
        """Waits in short slices, so an interrupt is heard while the program runs."""
        until = None if timeout is None else time.monotonic() + timeout
        while True:
            left = WAIT_SLICE_SECONDS if until is None else min(WAIT_SLICE_SECONDS, max(0, until - time.monotonic()))
            kernel32.WaitForSingleObject(self._process, int(left * 1000))
            code = self.poll()
            if code is not None:
                return code
            if until is not None and time.monotonic() >= until:
                raise subprocess.TimeoutExpired(str(self.pid), timeout)

    def kill(self):
        """Ends the program itself; its descendants end with the process that started it."""
        kernel32.TerminateProcess(self._process, 1)

    def release(self):
        """Stops ending the program's descendants when this process ends."""
        if self._job:
            _limit(self._job, LIMIT_BREAKAWAY_OK)
            kernel32.CloseHandle(self._job)
            self._job = None
