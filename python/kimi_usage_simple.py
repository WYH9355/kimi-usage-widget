import os
import sys
import json
import time
import ctypes
from ctypes import wintypes
from pathlib import Path
from datetime import datetime, timezone, timedelta

DS_RATES = {
    True: {'miss': 2.0, 'cache': 0.04, 'out': 8.0},
    False: {'miss': 1.0, 'cache': 0.02, 'out': 4.0},
}
BEIJING = timezone(timedelta(hours=8))


def is_peak(ms):
    dt = datetime.fromtimestamp(ms / 1000, tz=BEIJING)
    if dt.weekday() >= 5:
        return False
    mins = dt.hour * 60 + dt.minute
    return 9 * 60 <= mins < 12 * 60 or 14 * 60 <= mins < 18 * 60


def load_events(base):
    events = []
    sessions = base / 'sessions'
    if not sessions.exists():
        return events
    for w in sessions.rglob('wire.jsonl'):
        if 'agents' not in w.parts:
            continue
        try:
            with w.open('r', encoding='utf-8') as f:
                for line in f:
                    if 'usage.record' not in line:
                        continue
                    try:
                        d = json.loads(line)
                    except Exception:
                        continue
                    if d.get('type') != 'usage.record':
                        continue
                    u = d.get('usage') or {}
                    t = d.get('time')
                    if not isinstance(t, (int, float)):
                        continue
                    events.append((int(t), int(u.get('inputOther') or 0),
                                   int(u.get('inputCacheRead') or 0),
                                   int(u.get('inputCacheCreation') or 0),
                                   int(u.get('output') or 0)))
        except Exception:
            continue
    return events


def summarize(events, days, now_ms=None):
    now_ms = now_ms or int(time.time() * 1000)
    cutoff = now_ms - days * 86400 * 1000
    other = cache = creation = out = calls = 0
    cost = 0.0
    for t, o, c, cr, op in events:
        if t < cutoff:
            continue
        other += o
        cache += c
        creation += cr
        out += op
        calls += 1
        r = DS_RATES[is_peak(t)]
        cost += (o + cr) * r['miss'] / 1e6 + c * r['cache'] / 1e6 + op * r['out'] / 1e6
    total_in = other + cache + creation
    hit = (cache / total_in * 100.0) if total_in else 0.0
    return {'input': total_in, 'output': out, 'hit': hit, 'calls': calls,
            'uncached': other, 'cache_read': cache, 'cache_create': creation,
            'cost': cost}


def fmt(n):
    n = float(n)
    if n >= 1_000_000:
        return f'{n / 1_000_000:.2f}M'
    if n >= 1_000:
        return f'{n / 1_000:.1f}k'
    return f'{n:.0f}'


def base_dir():
    return Path(os.environ.get('KIMI_CODE_HOME') or (Path.home() / '.kimi-code'))


def enable_dpi_awareness():
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(1)
    except Exception:
        try:
            ctypes.windll.user32.SetProcessDPIAware()
        except Exception:
            pass


if sys.platform == 'win32':
    user32 = ctypes.WinDLL('user32', use_last_error=True)
    shell32 = ctypes.WinDLL('shell32', use_last_error=True)
    kernel32 = ctypes.WinDLL('kernel32', use_last_error=True)

    LR = ctypes.c_ssize_t
    WNDPROC = ctypes.WINFUNCTYPE(LR, wintypes.HWND, wintypes.UINT,
                                 wintypes.WPARAM, wintypes.LPARAM)

    class GUID(ctypes.Structure):
        _fields_ = [('Data1', wintypes.DWORD), ('Data2', wintypes.WORD),
                    ('Data3', wintypes.WORD), ('Data4', ctypes.c_ubyte * 8)]

    class NOTIFYICONDATAW(ctypes.Structure):
        _fields_ = [
            ('cbSize', wintypes.DWORD), ('hWnd', wintypes.HWND),
            ('uID', wintypes.UINT), ('uFlags', wintypes.UINT),
            ('uCallbackMessage', wintypes.UINT), ('hIcon', wintypes.HICON),
            ('szTip', wintypes.WCHAR * 128), ('dwState', wintypes.DWORD),
            ('dwStateMask', wintypes.DWORD), ('szInfo', wintypes.WCHAR * 256),
            ('uVersion', wintypes.UINT), ('szInfoTitle', wintypes.WCHAR * 64),
            ('dwInfoFlags', wintypes.DWORD), ('guidItem', GUID),
            ('hBalloonIcon', wintypes.HICON),
        ]

    class WNDCLASSW(ctypes.Structure):
        _fields_ = [
            ('style', wintypes.UINT), ('lpfnWndProc', WNDPROC),
            ('cbClsExtra', ctypes.c_int), ('cbWndExtra', ctypes.c_int),
            ('hInstance', wintypes.HINSTANCE), ('hIcon', wintypes.HICON),
            ('hCursor', wintypes.HANDLE), ('hbrBackground', wintypes.HBRUSH),
            ('lpszMenuName', wintypes.LPCWSTR), ('lpszClassName', wintypes.LPCWSTR),
        ]

    class POINT(ctypes.Structure):
        _fields_ = [('x', wintypes.LONG), ('y', wintypes.LONG)]

    user32.DefWindowProcW.restype = LR
    user32.DefWindowProcW.argtypes = [wintypes.HWND, wintypes.UINT,
                                      wintypes.WPARAM, wintypes.LPARAM]
    user32.GetParent.restype = wintypes.HWND
    user32.GetParent.argtypes = [wintypes.HWND]
    user32.GetWindowLongW.restype = wintypes.LONG
    user32.GetWindowLongW.argtypes = [wintypes.HWND, ctypes.c_int]
    user32.SetWindowLongW.restype = wintypes.LONG
    user32.SetWindowLongW.argtypes = [wintypes.HWND, ctypes.c_int, wintypes.LONG]
    user32.LoadIconW.restype = wintypes.HICON
    user32.LoadIconW.argtypes = [wintypes.HINSTANCE, ctypes.c_void_p]
    user32.LoadImageW.restype = wintypes.HANDLE
    user32.LoadImageW.argtypes = [wintypes.HINSTANCE, wintypes.LPCWSTR, wintypes.UINT, ctypes.c_int, ctypes.c_int, wintypes.UINT]
    user32.CreateWindowExW.restype = wintypes.HWND
    user32.CreateWindowExW.argtypes = [wintypes.DWORD, wintypes.LPCWSTR, wintypes.LPCWSTR,
                                       wintypes.DWORD, ctypes.c_int, ctypes.c_int,
                                       ctypes.c_int, ctypes.c_int, wintypes.HWND,
                                       wintypes.HMENU, wintypes.HINSTANCE, wintypes.LPVOID]
    user32.RegisterClassW.restype = wintypes.ATOM
    user32.RegisterClassW.argtypes = [ctypes.POINTER(WNDCLASSW)]
    user32.GetCursorPos.restype = wintypes.BOOL
    user32.GetCursorPos.argtypes = [ctypes.POINTER(POINT)]
    user32.SetWindowPos.restype = wintypes.BOOL
    user32.SetWindowPos.argtypes = [wintypes.HWND, wintypes.HWND, ctypes.c_int, ctypes.c_int,
                                    ctypes.c_int, ctypes.c_int, wintypes.UINT]
    kernel32.GetModuleHandleW.restype = wintypes.HMODULE
    kernel32.GetModuleHandleW.argtypes = [wintypes.LPCWSTR]
    shell32.Shell_NotifyIconW.restype = wintypes.BOOL
    shell32.Shell_NotifyIconW.argtypes = [wintypes.DWORD, ctypes.POINTER(NOTIFYICONDATAW)]


def run_gui():
    enable_dpi_awareness()
    import tkinter as tk

    bg = '#16171d'
    card = '#20222b'
    fg = '#e8eaf1'
    muted = '#a3a8bc'
    accent = '#7aa2f7'
    font_name = 'Microsoft YaHei UI'

    root = tk.Tk()
    root.title('Kimi Code 用量')
    root.configure(bg=bg)
    ico_path = Path(__file__).with_name('kimi_usage.ico')
    if ico_path.exists():
        try:
            root.iconbitmap(str(ico_path))
        except Exception:
            pass
    scale = max(1.0, root.winfo_fpixels('1i') / 96.0)

    def P(v):
        return int(round(v * scale))

    def F(size, weight='normal'):
        return (font_name, -max(1, P(size)), weight)

    root.attributes('-topmost', True)

    header = tk.Frame(root, bg=bg)
    header.pack(fill='x', padx=P(16), pady=(P(12), P(6)))
    tk.Label(header, text='Kimi Code 用量', bg=bg, fg=fg,
             font=F(17, 'bold')).pack(side='left')
    status = tk.Label(header, text='', bg=bg, fg=muted, font=F(13))
    status.pack(side='left', padx=P(10))

    def refresh():
        events = load_events(base_dir())
        costs = {}
        for days, widgets in cards:
            s = summarize(events, days)
            widgets['input'].config(text=fmt(s['input']))
            widgets['output'].config(text=fmt(s['output']))
            widgets['hit'].config(text=f"{s['hit']:.1f}%")
            widgets['sub'].config(text=f"{s['calls']} 次请求")
            costs[days] = s['cost']
        price_line.config(text=f"等效 DS 价（deepseek-flash）：7 天 ¥{costs[7]:.2f} · 30 天 ¥{costs[30]:.2f}")
        status.config(text=datetime.now().strftime('更新于 %H:%M'))

    def make_card(parent, title, first=True):
        f = tk.Frame(parent, bg=card, highlightthickness=1, highlightbackground='#2b2e3a')
        f.pack(side='left', fill='x', expand=True,
               padx=(0, P(8)) if first else (P(8), 0))
        top = tk.Frame(f, bg=card)
        top.pack(fill='x', padx=P(14), pady=(P(12), P(2)))
        tk.Label(top, text=title, bg=card, fg=accent,
                 font=F(15, 'bold')).pack(side='left')
        sub = tk.Label(top, text='0 次请求', bg=card, fg=muted, font=F(12))
        sub.pack(side='right')
        widgets = {'sub': sub}
        for key, label in (('input', '输入 tokens'), ('output', '输出 tokens'), ('hit', '缓存命中率')):
            row = tk.Frame(f, bg=card)
            row.pack(fill='x', padx=P(14), pady=P(4))
            tk.Label(row, text=label, bg=card, fg=muted,
                     font=F(13)).pack(side='left')
            val = tk.Label(row, text='—', bg=card, fg=fg,
                           font=F(15, 'bold'))
            val.pack(side='right')
            widgets[key] = val
        return widgets

    body = tk.Frame(root, bg=bg)
    body.pack(fill='x', padx=P(16), pady=(0, P(8)))
    cards = []
    for i, (days, title) in enumerate(((7, '近 7 天'), (30, '近 30 天'))):
        cards.append((days, make_card(body, title, first=(i == 0))))

    footer = tk.Frame(root, bg=bg)
    footer.pack(fill='x', padx=P(16), pady=(0, P(12)))
    price_line = tk.Label(footer, text='等效 DS 价（deepseek-flash）：—', bg=bg, fg=muted,
                          font=F(13))
    price_line.pack(side='left')
    tk.Button(footer, text='刷新', command=refresh, bg='#2b2e3a', fg=fg,
              activebackground='#3a3e4d', activeforeground=fg, relief='flat',
              padx=P(16), pady=P(5), font=F(12)).pack(side='right')

    def auto_refresh():
        refresh()
        root.after(60000, auto_refresh)

    auto_refresh()
    root.update_idletasks()
    root.geometry(f'{max(P(520), root.winfo_reqwidth())}x{root.winfo_reqheight()}')

    tray = {}

    def show_window():
        root.deiconify()
        root.lift()
        root.attributes('-topmost', True)
        root.focus_force()

    def quit_app():
        try:
            if tray.get('nid'):
                shell32.Shell_NotifyIconW(2, ctypes.byref(tray['nid']))
        except Exception:
            pass
        root.destroy()

    menu = tk.Menu(root, tearoff=0, bg=card, fg=fg, activebackground='#3a3e4d',
                   activeforeground=fg, font=F(12))
    menu.add_command(label='显示窗口', command=show_window)
    menu.add_separator()
    menu.add_command(label='退出', command=quit_app)

    def popup_menu(x, y):
        try:
            menu.tk_popup(x, y)
        finally:
            menu.grab_release()

    root.protocol('WM_DELETE_WINDOW', root.withdraw)

    if sys.platform == 'win32':
        WM_APP = 0x8000
        WM_TRAY = WM_APP + 1
        WM_LBUTTONUP = 0x0202
        WM_LBUTTONDBLCLK = 0x0203
        WM_RBUTTONUP = 0x0205
        WM_CONTEXTMENU = 0x007B
        GWL_STYLE = -16
        WS_MINIMIZEBOX = 0x00020000
        WS_MAXIMIZEBOX = 0x00010000
        SWP_NOSIZE = 0x0001
        SWP_NOMOVE = 0x0002
        SWP_NOZORDER = 0x0004
        SWP_FRAMECHANGED = 0x0020

        try:
            root.update()
            hwnd = root.winfo_id()
            parent = user32.GetParent(hwnd)
            if parent:
                hwnd = parent
            style = user32.GetWindowLongW(hwnd, GWL_STYLE)
            style &= ~WS_MINIMIZEBOX
            style &= ~WS_MAXIMIZEBOX
            user32.SetWindowLongW(hwnd, GWL_STYLE, style)
            user32.SetWindowPos(hwnd, None, 0, 0, 0, 0,
                                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED)
        except Exception:
            pass

        def wndproc(hwnd, msg, wparam, lparam):
            if msg == WM_TRAY:
                ev = lparam & 0xFFFF
                if ev == WM_RBUTTONUP:
                    pt = POINT()
                    user32.GetCursorPos(ctypes.byref(pt))
                    tray['pending'] = ('menu', pt.x, pt.y)
                elif ev in (WM_LBUTTONUP, WM_LBUTTONDBLCLK):
                    tray['pending'] = ('show',)
                return 0
            return user32.DefWindowProcW(hwnd, msg, wparam, lparam)

        try:
            proc_ref = WNDPROC(wndproc)
            class_name = 'KimiUsageSimpleTrayWindow'
            hinst = kernel32.GetModuleHandleW(None)
            wc = WNDCLASSW()
            wc.style = 0
            wc.lpfnWndProc = proc_ref
            wc.cbClsExtra = 0
            wc.cbWndExtra = 0
            wc.hInstance = hinst
            wc.hIcon = 0
            wc.hCursor = 0
            wc.hbrBackground = 0
            wc.lpszMenuName = None
            wc.lpszClassName = class_name
            user32.RegisterClassW(ctypes.byref(wc))
            hidden_hwnd = user32.CreateWindowExW(0, class_name, 'KimiUsageTray', 0,
                                                 0, 0, 0, 0, None, None, hinst, None)
            nid = NOTIFYICONDATAW()
            nid.cbSize = ctypes.sizeof(NOTIFYICONDATAW)
            nid.hWnd = hidden_hwnd
            nid.uID = 1
            nid.uFlags = 0x0001 | 0x0002 | 0x0004
            nid.uCallbackMessage = WM_TRAY
            hicon = None
            if ico_path.exists():
                hicon = user32.LoadImageW(None, str(ico_path), 1, 16, 16, 0x10)
            if not hicon:
                hicon = user32.LoadIconW(None, 32512)
            nid.hIcon = hicon
            nid.szTip = 'Kimi Code 用量（右键退出）'
            ok = shell32.Shell_NotifyIconW(0, ctypes.byref(nid))
            tray.update({'nid': nid, 'proc': proc_ref, 'window': hidden_hwnd})
        except Exception:
            pass

    def poll_tray():
        act = tray.get('pending')
        if act:
            tray['pending'] = None
            if act[0] == 'menu':
                popup_menu(act[1], act[2])
            elif act[0] == 'show':
                show_window()
        root.after(80, poll_tray)

    if '--tray-debug' in sys.argv:
        print('tray:', 'nid' in tray, flush=True)

    root.after(80, poll_tray)
    root.mainloop()


if __name__ == '__main__':
    if '--dump' in sys.argv:
        ev = load_events(base_dir())
        for d in (7, 30):
            s = summarize(ev, d)
            print(d, s)
    else:
        run_gui()
