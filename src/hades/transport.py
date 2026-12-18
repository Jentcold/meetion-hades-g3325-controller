"""ctypes HID transport for the Hades config interface (MI_02, usage page 0xFF00). Windows only."""
from __future__ import annotations

import ctypes
import ctypes.wintypes as W

VID_PID_MI = "vid_04d9&pid_a09f&mi_02"


class DeviceGone(Exception):
    """The mouse (or its config interface) is not reachable."""


class _GUID(ctypes.Structure):
    _fields_ = [("a", W.DWORD), ("b", W.WORD), ("c", W.WORD), ("d", ctypes.c_ubyte * 8)]


class _SPDID(ctypes.Structure):
    _fields_ = [("cbSize", W.DWORD), ("g", _GUID), ("flags", W.DWORD), ("res", ctypes.c_void_p)]


def _libs():
    hid = ctypes.WinDLL("hid")
    sa = ctypes.WinDLL("setupapi")
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    k32.CreateFileW.restype = W.HANDLE
    k32.CreateFileW.argtypes = [W.LPCWSTR, W.DWORD, W.DWORD, ctypes.c_void_p, W.DWORD, W.DWORD, W.HANDLE]
    k32.WriteFile.argtypes = [W.HANDLE, ctypes.c_void_p, W.DWORD, ctypes.POINTER(W.DWORD), ctypes.c_void_p]
    k32.CloseHandle.argtypes = [W.HANDLE]
    sa.SetupDiGetClassDevsW.restype = ctypes.c_void_p
    sa.SetupDiGetClassDevsW.argtypes = [ctypes.POINTER(_GUID), W.LPCWSTR, W.HWND, W.DWORD]
    sa.SetupDiEnumDeviceInterfaces.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.POINTER(_GUID), W.DWORD,
                                               ctypes.POINTER(_SPDID)]
    sa.SetupDiGetDeviceInterfaceDetailW.argtypes = [ctypes.c_void_p, ctypes.POINTER(_SPDID), ctypes.c_void_p, W.DWORD,
                                                    ctypes.POINTER(W.DWORD), ctypes.c_void_p]
    sa.SetupDiDestroyDeviceInfoList.argtypes = [ctypes.c_void_p]
    for f in ("HidD_SetFeature", "HidD_GetFeature"):
        getattr(hid, f).argtypes = [W.HANDLE, ctypes.c_void_p, W.ULONG]
    return hid, sa, k32


def find_paths(match: str = VID_PID_MI) -> list[str]:
    hid, sa, _ = _libs()
    g = _GUID()
    hid.HidD_GetHidGuid(ctypes.byref(g))
    h = sa.SetupDiGetClassDevsW(ctypes.byref(g), None, None, 0x12)  # PRESENT | DEVICEINTERFACE
    out, i = [], 0
    try:
        while True:
            d = _SPDID()
            d.cbSize = ctypes.sizeof(_SPDID)
            if not sa.SetupDiEnumDeviceInterfaces(h, None, ctypes.byref(g), i, ctypes.byref(d)):
                break
            i += 1
            need = W.DWORD()
            sa.SetupDiGetDeviceInterfaceDetailW(h, ctypes.byref(d), None, 0, ctypes.byref(need), None)
            buf = ctypes.create_string_buffer(need.value)
            ctypes.cast(buf, ctypes.POINTER(W.DWORD))[0] = 8 if ctypes.sizeof(ctypes.c_void_p) == 8 else 6
            if sa.SetupDiGetDeviceInterfaceDetailW(h, ctypes.byref(d), buf, need, None, None):
                p = ctypes.wstring_at(ctypes.addressof(buf) + 4)
                if match in p.lower():
                    out.append(p)
    finally:
        sa.SetupDiDestroyDeviceInfoList(h)
    return out


def is_present() -> bool:
    try:
        return bool(find_paths())
    except OSError:
        return False


class HidTransport:
    """Feature reports (9 bytes incl. report ID 0) and output reports (33 bytes incl. ID 0)."""

    def __init__(self, handle, libs):
        self._h = handle
        self._hid, _, self._k32 = libs

    @classmethod
    def open(cls) -> "HidTransport":
        libs = _libs()
        paths = find_paths()
        if not paths:
            raise DeviceGone("Hades mouse not found")
        h = libs[2].CreateFileW(paths[0], 0xC0000000, 3, None, 3, 0, None)  # R/W, share R/W, OPEN_EXISTING
        if h in (None, W.HANDLE(-1).value):
            raise DeviceGone(f"cannot open mouse (error {ctypes.get_last_error()})")
        return cls(h, libs)

    def send_feature(self, b8: bytes) -> None:
        buf = ctypes.create_string_buffer(b"\0" + bytes(b8), 9)
        if not self._hid.HidD_SetFeature(self._h, buf, 9):
            raise DeviceGone(f"SET_FEATURE failed (error {ctypes.get_last_error()})")

    def write_output(self, b32: bytes) -> None:
        buf = ctypes.create_string_buffer(b"\0" + bytes(b32).ljust(32, b"\0"), 33)
        n = W.DWORD()
        if not self._k32.WriteFile(self._h, buf, 33, ctypes.byref(n), None) or n.value != 33:
            raise DeviceGone(f"output report failed (error {ctypes.get_last_error()})")

    def get_feature(self) -> bytes:
        buf = ctypes.create_string_buffer(9)
        if not self._hid.HidD_GetFeature(self._h, buf, 9):
            raise DeviceGone(f"GET_FEATURE failed (error {ctypes.get_last_error()})")
        return buf.raw[1:9]

    def close(self) -> None:
        if self._h:
            self._k32.CloseHandle(self._h)
            self._h = None
