#![windows_subsystem = "windows"]
mod session;
mod still;
mod updates;
use std::{
    env, fs,
    mem::{size_of, zeroed},
    path::PathBuf,
    ptr::{null, null_mut},
    time::{Duration, Instant},
};
use windows::{
    core::{Interface, Result as Win, HSTRING},
    Foundation::{
        Numerics::{Vector2, Vector3},
        Uri,
    },
    Media::{Core::MediaSource, Playback::*},
    Win32::System::WinRT::{Composition::ICompositorDesktopInterop, *},
    UI::Composition::{Desktop::DesktopWindowTarget, *},
};
use windows_sys::Win32::{
    Foundation::*,
    Graphics::Gdi::*,
    System::{LibraryLoader::GetModuleHandleW, Power::*, RemoteDesktop::*},
    UI::{HiDpi::*, WindowsAndMessaging::*},
};
const CTRL: &str = "RustWall.Control.1";
const CMD: u32 = WM_APP + 77;
const LOCK: u32 = WM_APP + 86;
fn w(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(Some(0)).collect()
}
fn data() -> PathBuf {
    PathBuf::from(env::var_os("LOCALAPPDATA").unwrap()).join("RustWall")
}
fn status(s: &str) {
    let _ = fs::write(data().join("status.txt"), s);
}
fn check() -> bool {
    static TEST: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *TEST.get_or_init(|| env::args().any(|a| a == "--check"))
}
fn log(s: &str) {
    if check() {
        use std::io::Write;
        if let Ok(mut f) = fs::OpenOptions::new()
            .append(true)
            .create(true)
            .open("report.txt")
        {
            let _ = writeln!(f, "{s}");
        }
    }
}
#[derive(Clone, Default)]
struct Settings {
    paths: Vec<String>,
    audio: bool,
    level: f64,
    fade: f64,
    effect: usize,
    fit: usize,
    shuffle: bool,
    full: bool,
    battery: bool,
    exact_resume: bool,
    rate: usize,
}
fn config() -> String {
    let source = fs::read_to_string(if check() {
        PathBuf::from("check.cfg")
    } else {
        data().join("playlist.cfg")
    })
    .unwrap_or_default();
    source.replace("\r", "")
}
fn settings() -> Settings {
    let src = config();
    let mut common = parse(src.split("\n@").next().unwrap_or(""));
    if common.paths.is_empty() && src.contains("\n@separate\n") {
        for entry in src.split("\n@").skip(1) {
            if let Some((_, body)) = entry.split_once('\n') {
                let option = parse(body);
                if !option.paths.is_empty() {
                    common = option;
                    common.audio = false;
                    break;
                }
            }
        }
    }
    common
}
fn parse(source: &str) -> Settings {
    let mut lines = source.trim_start_matches('\u{feff}').lines();
    let tokens = lines
        .next()
        .unwrap_or("")
        .split_whitespace()
        .collect::<Vec<_>>();
    let get = |i: usize| {
        tokens
            .get(i)
            .and_then(|x| x.parse::<usize>().ok())
            .unwrap_or(0)
    };
    let paths = lines
        .filter_map(|s| s.strip_prefix("1|"))
        .filter(|s| still::supported(s) && std::path::Path::new(s).is_file())
        .map(String::from)
        .collect();
    Settings {
        paths,
        audio: get(0) == 1,
        level: get(1).min(100) as f64 / 100.,
        effect: get(2),
        fade: if get(2) == 0 {
            0.
        } else {
            get(3).clamp(250, 5000) as f64 / 1000.
        },
        fit: get(4),
        shuffle: get(5) == 1,
        full: get(6) == 1,
        battery: get(7) == 1,
        exact_resume: get(9) == 1,
        rate: get(8),
    }
}
unsafe fn child(parent: HWND, class: &str) -> HWND {
    FindWindowExW(parent, null_mut(), w(class).as_ptr(), null())
}
unsafe fn host() -> Option<(HWND, HWND)> {
    let prog = FindWindowW(w("Progman").as_ptr(), null());
    if prog.is_null() {
        return None;
    }
    if !child(prog, "SHELLDLL_DefView").is_null() && !child(prog, "WorkerW").is_null() {
        return Some((prog, child(prog, "SHELLDLL_DefView")));
    }
    let mut out = 0;
    SendMessageTimeoutW(prog, 0x052c, 13, 0, SMTO_ABORTIFHUNG, 500, &mut out);
    SendMessageTimeoutW(prog, 0x052c, 13, 1, SMTO_ABORTIFHUNG, 500, &mut out);
    let view = child(prog, "SHELLDLL_DefView");
    let worker = child(prog, "WorkerW");
    log(&format!(
        "Progman={prog:?} DefView={view:?} worker={worker:?} style={:x}",
        GetWindowLongW(prog, GWL_EXSTYLE)
    ));
    if !view.is_null() && !worker.is_null() {
        return Some((prog, view));
    }
    let mut h = GetTopWindow(null_mut());
    while !h.is_null() {
        if !child(h, "SHELLDLL_DefView").is_null() {
            let next = FindWindowExW(null_mut(), h, w("WorkerW").as_ptr(), null());
            if !next.is_null() {
                return Some((next, HWND_BOTTOM));
            }
        }
        h = GetWindow(h, GW_HWNDNEXT);
    }
    None
}
unsafe extern "system" fn proc(h: HWND, m: u32, a: WPARAM, b: LPARAM) -> LRESULT {
    match m {
        WM_NCHITTEST => HTTRANSPARENT as isize,
        WM_ERASEBKGND => 1,
        WM_MOUSEACTIVATE => MA_NOACTIVATE as isize,
        WM_WTSSESSION_CHANGE => {
            PostMessageW(h, LOCK, a, b);
            0
        }
        WM_CLOSE => {
            PostQuitMessage(0);
            0
        }
        WM_DESTROY => {
            PostQuitMessage(0);
            0
        }
        _ => DefWindowProcW(h, m, a, b),
    }
}
unsafe fn class(name: &str) {
    let c = w(name);
    let wc = WNDCLASSW {
        lpfnWndProc: Some(proc),
        hInstance: GetModuleHandleW(null()),
        lpszClassName: c.as_ptr(),
        ..zeroed()
    };
    RegisterClassW(&wc);
}
unsafe fn create(name: &str, parent: HWND, style: u32, ex: u32) -> HWND {
    CreateWindowExW(
        ex,
        w(name).as_ptr(),
        null(),
        style,
        0,
        0,
        1,
        1,
        parent,
        null_mut(),
        GetModuleHandleW(null()),
        null(),
    )
}

#[derive(Clone)]
struct Monitor {
    id: String,
    name: String,
    r: RECT,
    primary: bool,
}
impl Monitor {
    fn row(&self) -> String {
        format!(
            "{}|{}|{}|{}|{}|{}|{}",
            self.id,
            self.name,
            self.r.right - self.r.left,
            self.r.bottom - self.r.top,
            self.r.left,
            self.r.top,
            self.primary as u8
        )
    }
}
unsafe fn displays() -> Vec<Monitor> {
    unsafe extern "system" fn each(m: HMONITOR, _: HDC, _: *mut RECT, l: LPARAM) -> BOOL {
        let mut info: MONITORINFOEXW = zeroed();
        info.monitorInfo.cbSize = size_of::<MONITORINFOEXW>() as u32;
        if GetMonitorInfoW(m, &mut info.monitorInfo) == 0 {
            return 1;
        }
        let text = |v: &[u16]| {
            String::from_utf16_lossy(&v[..v.iter().position(|a| *a == 0).unwrap_or(v.len())])
        };
        let mut d: DISPLAY_DEVICEW = zeroed();
        d.cb = size_of::<DISPLAY_DEVICEW>() as u32;
        EnumDisplayDevicesW(info.szDevice.as_ptr(), 0, &mut d, 1);
        let name = text(&info.szDevice);
        let mut id = text(&d.DeviceID);
        if id.is_empty() {
            id = name.clone();
        }
        (*(l as *mut Vec<Monitor>)).push(Monitor {
            id,
            name,
            r: info.monitorInfo.rcMonitor,
            primary: info.monitorInfo.dwFlags & 1 != 0,
        });
        1
    }
    let mut v: Vec<Monitor> = vec![];
    EnumDisplayMonitors(null_mut(), null(), Some(each), &mut v as *mut _ as _);
    v.sort_by_key(|m| (!m.primary, m.r.left, m.r.top));
    v
}
fn rows(v: &[Monitor]) -> String {
    v.iter().map(Monitor::row).collect::<Vec<_>>().join("\n")
}
unsafe fn screen() -> RECT {
    let left = GetSystemMetrics(SM_XVIRTUALSCREEN);
    let top = GetSystemMetrics(SM_YVIRTUALSCREEN);
    RECT {
        left,
        top,
        right: left + GetSystemMetrics(SM_CXVIRTUALSCREEN),
        bottom: top + GetSystemMetrics(SM_CYVIRTUALSCREEN),
    }
}
unsafe fn place(h: HWND, parent: HWND, after: HWND) {
    let r = screen();
    let mut origin = POINT {
        x: r.left,
        y: r.top,
    };
    ScreenToClient(parent, &mut origin);
    SetWindowPos(
        h,
        after,
        origin.x,
        origin.y,
        r.right - r.left,
        r.bottom - r.top,
        SWP_NOACTIVATE,
    );
}
// Remove the area hidden by each opaque application, including tiled windows.
fn subtract(r: RECT, w: RECT, out: &mut Vec<RECT>) {
    let left = r.left.max(w.left);
    let right = r.right.min(w.right);
    let top = r.top.max(w.top);
    let bottom = r.bottom.min(w.bottom);
    if left >= right || top >= bottom {
        out.push(r);
        return;
    }
    if r.top < top {
        out.push(RECT { bottom: top, ..r })
    }
    if bottom < r.bottom {
        out.push(RECT { top: bottom, ..r })
    }
    if r.left < left {
        out.push(RECT {
            top,
            bottom,
            right: left,
            ..r
        })
    }
    if right < r.right {
        out.push(RECT {
            top,
            bottom,
            left: right,
            ..r
        })
    }
}
unsafe extern "system" fn cover_window(h: HWND, param: LPARAM) -> BOOL {
    use windows_sys::Win32::Graphics::Dwm::*;
    if IsWindowVisible(h) == 0
        || IsIconic(h) != 0
        || GetWindowLongW(h, GWL_EXSTYLE) as u32
            & (WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_TRANSPARENT)
            != 0
    {
        return 1;
    }
    let mut name = [0; 128];
    let n = GetClassNameW(h, name.as_mut_ptr(), 128);
    if matches!(
        String::from_utf16_lossy(&name[..n as usize]).as_str(),
        "Progman"
            | "WorkerW"
            | "Shell_TrayWnd"
            | "Shell_SecondaryTrayWnd"
            | "RustWall.Canvas"
            | "Windows.UI.Core.CoreWindow"
    ) {
        return 1;
    }
    let mut cloaked = 0u32;
    if DwmGetWindowAttribute(
        h,
        DWMWA_CLOAKED as u32,
        (&mut cloaked as *mut u32).cast(),
        4,
    ) == 0
        && cloaked != 0
    {
        return 1;
    }
    let mut w: RECT = zeroed();
    if DwmGetWindowAttribute(
        h,
        DWMWA_EXTENDED_FRAME_BOUNDS as u32,
        (&mut w as *mut RECT).cast(),
        size_of::<RECT>() as u32,
    ) != 0
        && GetWindowRect(h, &mut w) == 0
    {
        return 1;
    }
    let remaining = &mut *(param as *mut Vec<RECT>);
    if remaining.len() > 128 {
        return 0;
    }
    for r in std::mem::take(remaining) {
        subtract(r, w, remaining)
    }
    (!remaining.is_empty()) as BOOL
}
unsafe fn full(area: RECT) -> bool {
    let mut info: MONITORINFO = zeroed();
    info.cbSize = size_of::<MONITORINFO>() as u32;
    let screen =
        if GetMonitorInfoW(MonitorFromRect(&area, MONITOR_DEFAULTTONEAREST), &mut info) != 0 {
            info.rcWork
        } else {
            area
        };
    let mut remaining = vec![screen];
    EnumWindows(
        Some(cover_window),
        (&mut remaining as *mut Vec<RECT>) as isize,
    );
    remaining.is_empty()
}
#[test]
fn tiled_coverage() {
    let r = RECT {
        left: -1920,
        right: 0,
        top: 222,
        bottom: 1302,
    };
    let mut out = vec![];
    subtract(r, RECT { right: -960, ..r }, &mut out);
    assert_eq!(out.len(), 1);
    let mut tail = vec![];
    subtract(out[0], RECT { left: -959, ..r }, &mut tail);
    assert_eq!(tail[0].right - tail[0].left, 1);
    tail.clear();
    subtract(out[0], RECT { left: -960, ..r }, &mut tail);
    assert!(tail.is_empty());
}
fn eco_path(path: &str, rate: usize) -> Option<String> {
    use std::os::windows::fs::MetadataExt;
    if !matches!(rate, 6 | 12 | 24) || check() {
        return None;
    }
    let m = fs::metadata(path).ok()?;
    let key = format!("{}|{}|{}|{}|", path, m.last_write_time(), m.len(), rate);
    for item in fs::read_dir(data().join("Eco")).ok()?.flatten() {
        let f = item.path();
        if f.extension().and_then(|s| s.to_str()) != Some("txt") {
            continue;
        }
        let Ok(record) = fs::read_to_string(&f) else {
            continue;
        };
        if let Some(len) = record.strip_prefix(&key) {
            let video = f.with_extension("mp4");
            if let Ok(meta) = fs::metadata(&video) {
                if meta.len() > 0 && Some(meta.len()) == len.parse().ok() {
                    return video.to_str().map(String::from);
                }
            }
        }
    }
    None
}
struct Desktop {
    comp: Compositor,
    _target: DesktopWindowTarget,
    root: ContainerVisual,
}
impl Desktop {
    unsafe fn new(h: HWND) -> Win<Self> {
        let comp = Compositor::new()?;
        let interop: ICompositorDesktopInterop = comp.cast()?;
        let target =
            interop.CreateDesktopWindowTarget(windows::Win32::Foundation::HWND(h), true)?;
        let root = comp.CreateContainerVisual()?;
        root.SetRelativeSizeAdjustment(Vector2 { X: 1., Y: 1. })?;
        target.SetRoot(&root)?;
        let black = comp.CreateSpriteVisual()?;
        black.SetRelativeSizeAdjustment(Vector2 { X: 1., Y: 1. })?;
        black.SetBrush(&comp.CreateColorBrushWithColor(windows::UI::Color {
            A: 255,
            R: 0,
            G: 0,
            B: 0,
        })?)?;
        root.Children()?.InsertAtBottom(&black)?;
        Ok(Self {
            comp,
            _target: target,
            root,
        })
    }
}

struct Scene {
    comp: Compositor,
    views: Vec<(ContainerVisual, RECT)>,
    parent: ContainerVisual,
}
impl Drop for Scene {
    fn drop(&mut self) {
        for (v, _) in &self.views {
            let _ = self.parent.Children().and_then(|c| c.Remove(v));
        }
    }
}
impl Desktop {
    unsafe fn groups(
        &self,
        monitors: &[Monitor],
        default: Settings,
    ) -> Result<Vec<(Scene, Playlist)>, String> {
        let cfg = config();
        let separate = cfg.contains("\n@separate\n");
        let mut groups = vec![];
        let bounds = screen();
        for chunk in monitors.chunks(if separate { 1 } else { monitors.len().max(1) }) {
            let mut opts = default.clone();
            if separate {
                opts.audio = false;
                for block in cfg.split("\n@").skip(1) {
                    if let Some((id, body)) = block.split_once('\n') {
                        if id == chunk[0].id {
                            let own = parse(body);
                            if !own.paths.is_empty() {
                                opts = own;
                            }
                            break;
                        }
                    }
                }
            }
            let mut scene = Scene {
                comp: self.comp.clone(),
                parent: self.root.clone(),
                views: vec![],
            };
            for m in chunk {
                let r = m.r;
                let create = || -> Win<ContainerVisual> {
                    let v = self.comp.CreateContainerVisual()?;
                    v.SetOffset(Vector3 {
                        X: (r.left - bounds.left) as f32,
                        Y: (r.top - bounds.top) as f32,
                        Z: 0.,
                    })?;
                    v.SetSize(Vector2 {
                        X: (r.right - r.left) as f32,
                        Y: (r.bottom - r.top) as f32,
                    })?;
                    v.SetClip(&self.comp.CreateInsetClip()?)?;
                    self.root.Children()?.InsertAtTop(&v)?;
                    Ok(v)
                };
                scene.views.push((create().map_err(|e| e.to_string())?, r));
            }
            let list = Playlist::load(&scene, opts).map_err(|e| e.to_string())?;
            groups.push((scene, list));
        }
        if groups.is_empty() {
            return Err("No hay pantallas disponibles".into());
        }
        Ok(groups)
    }
}
struct Clip {
    player: MediaPlayer,
    session: MediaPlaybackSession,
    visuals: Vec<(ContainerVisual, SpriteVisual)>,
    _surface: Option<MediaPlayerSurface>,
    image: Option<still::Still>,
    rate: usize,
    output: (u32, u32),
    index: usize,
    born: Instant,
    started: bool,
    resume_at: Option<f64>,
    released: bool,
}
impl Clip {
    fn new(scene: &Scene, opts: &Settings, i: usize) -> Win<Self> {
        let player = MediaPlayer::new()?;
        player.SetAutoPlay(false)?;
        // Local MP4s do not need the long network playback queue.
        let _ = player.SetRealTimePlayback(true);
        player.SetIsMuted(!opts.audio)?;
        player.SetVolume(0.)?;
        if let Ok(cmd) = player.CommandManager() {
            let _ = cmd.SetIsEnabled(false);
        }
        let cached = eco_path(&opts.paths[i], opts.rate);
        let url = Uri::CreateUri(&HSTRING::from(format!(
            "file:///{}",
            cached
                .as_ref()
                .unwrap_or(&opts.paths[i])
                .replace('\\', "/")
                .replace('%', "%25")
                .replace('#', "%23")
                .replace('?', "%3F")
        )))?;
        let session = player.PlaybackSession()?;
        let (surface, image, brush, output) = if still::is_image(&opts.paths[i]) {
            let img = unsafe { still::load(&scene.comp, &opts.paths[i])? };
            let brush = scene.comp.CreateSurfaceBrushWithSurface(&img.surface)?;
            let size = img.size;
            (None, Some(img), brush, size)
        } else {
            let media = MediaSource::CreateFromUri(&url)?;
            player.SetSource(&media)?;
            player.SetIsLoopingEnabled(opts.paths.len() == 1)?;

            // MediaPlayer defaults to a 640x360 texture independently of the file.
            // Allocate a full viewport before playback, then match the decoded frame.
            let (_, area) = scene
                .views
                .iter()
                .max_by_key(|(_, r)| (r.right - r.left) * (r.bottom - r.top))
                .unwrap();
            player.SetSurfaceSize(windows::Foundation::Size {
                Width: (area.right - area.left) as f32,
                Height: (area.bottom - area.top) as f32,
            })?;
            let surface = player.GetSurface(&scene.comp)?;
            let brush = scene
                .comp
                .CreateSurfaceBrushWithSurface(&surface.CompositionSurface()?)?;
            (Some(surface), None, brush, (0, 0))
        };
        brush.SetBitmapInterpolationMode(CompositionBitmapInterpolationMode::Linear)?;
        brush.SetStretch(screen_stretch(opts.fit))?;
        brush.SetHorizontalAlignmentRatio(0.5)?;
        brush.SetVerticalAlignmentRatio(0.5)?;
        let mut visuals = vec![];
        for (root, _) in &scene.views {
            let visual = scene.comp.CreateSpriteVisual()?;
            visual.SetRelativeSizeAdjustment(Vector2 { X: 1., Y: 1. })?;
            visual.SetBrush(&brush)?;
            visual.SetOpacity(0.)?;
            root.Children()?.InsertAtTop(&visual)?;
            visuals.push((root.clone(), visual));
        }
        Ok(Self {
            player,
            session,
            visuals,
            _surface: surface,
            rate: if cached.is_some() { opts.rate } else { 0 },
            output,
            image,

            index: i,
            born: Instant::now(),
            started: false,
            resume_at: None,
            released: false,
        })
    }
    fn play(&mut self) {
        if !self.started {
            self.started = true;
            if self.image.is_some() {
                self.born = Instant::now()
            } else {
                let _ = self.player.Play();
            }
        }
    }
    fn ready(&mut self) -> bool {
        if self.output != (0, 0) {
            return true;
        }
        let (width, height) = (
            self.session.NaturalVideoWidth().unwrap_or(0),
            self.session.NaturalVideoHeight().unwrap_or(0),
        );
        if width == 0 || height == 0 || self.duration() <= 0. {
            return false;
        }
        match self.player.SetSurfaceSize(windows::Foundation::Size {
            Width: width as f32,
            Height: height as f32,
        }) {
            Ok(()) => {
                self.output = (width, height);
                log(&format!("Surface {width}x{height}"));
                true
            }
            Err(e) => {
                log(&format!("Surface error {e}"));
                false
            }
        }
    }
    fn position(&self) -> f64 {
        if let Some(at) = self.resume_at {
            return at;
        }
        if self.image.is_some() {
            return self.born.elapsed().as_secs_f64();
        }
        self.session
            .Position()
            .map_or(0., |t| t.Duration as f64 / 1e7)
    }
    fn duration(&self) -> f64 {
        if self.image.is_some() {
            return 15.0;
        }
        self.session
            .NaturalDuration()
            .map_or(0., |t| t.Duration as f64 / 1e7)
    }
    fn mix(&self, opacity: f32, level: f64) {
        for (_, v) in &self.visuals {
            let _ = v.SetOpacity(opacity.clamp(0., 1.));
        }
        let _ = self.player.SetVolume(level.clamp(0., 1.));
    }
}
impl Clip {
    fn release(&mut self) {
        if self.released {
            return;
        }
        self.released = true;
        let _ = self.player.Pause();
        for (root, v) in &self.visuals {
            let _ = root.Children().and_then(|c| c.Remove(v));
        }
        self.visuals.clear();
        self._surface = None;
        let _ = self.player.Close();
    }
}
impl Drop for Clip {
    fn drop(&mut self) {
        self.release();
    }
}

struct Playlist {
    opts: Settings,
    main: Clip,
    next: Option<Clip>,
    mixing: Option<Instant>,
    paused: bool,
    manual: bool,
    locked: bool,
    near_end: bool,
    hidden_since: Option<Instant>,
    coverage_check: Instant,
    covered: bool,
    shown: bool,
    count: usize,
    broken: Vec<usize>,
    last: Instant,
}
impl Playlist {
    fn load(scene: &Scene, opts: Settings) -> Win<Self> {
        let main = Clip::new(scene, &opts, 0)?;
        Ok(Self {
            opts,
            main,
            next: None,
            mixing: None,
            paused: false,
            manual: false,
            locked: false,
            near_end: false,
            hidden_since: None,
            coverage_check: Instant::now(),
            covered: false,
            shown: false,
            count: 0,
            broken: vec![],
            last: Instant::now(),
        })
    }
    fn name(&self) -> String {
        std::path::Path::new(&self.opts.paths[self.main.index])
            .file_name()
            .unwrap_or_default()
            .to_string_lossy()
            .into_owned()
    }
    fn publish(&self) {
        let label = if self.paused {
            "En pausa"
        } else {
            "Reproduciendo"
        };
        if !check() {
            status(&format!(
                "{} · {}{}",
                label,
                self.name(),
                if self.broken.is_empty() {
                    String::new()
                } else {
                    format!(" · {} omitidos", self.broken.len())
                }
            ));
        }
        log(&format!(
            "{label} index={} duration={} width={:?} pos={}",
            self.main.index,
            self.main.duration(),
            self.main.output.0,
            self.main.position()
        ));
    }
    fn select(&self) -> Option<usize> {
        let n = self.opts.paths.len();
        let mut start = 1;
        if self.opts.shuffle && n > 2 {
            start += std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .unwrap_or_default()
                .subsec_nanos() as usize
                % (n - 1);
        }
        (0..n)
            .map(|j| (self.main.index + start + j) % n)
            .find(|k| *k != self.main.index && !self.broken.contains(k))
    }
    fn advance(&mut self, scene: &Scene) {
        if self.next.is_none() {
            while let Some(i) = self.select() {
                match Clip::new(scene, &self.opts, i) {
                    Ok(c) => {
                        self.next = Some(c);
                        break;
                    }
                    Err(_) => self.broken.push(i),
                }
            }
            if self.next.is_none() {
                let _ = self.main.player.SetIsLoopingEnabled(true);
            }
        }
    }
    unsafe fn step(
        &mut self,
        scene: &Scene,
        _h: HWND,
        skip: bool,
    ) -> std::result::Result<u32, String> {
        let now = Instant::now();
        let dt = now - self.last;
        self.last = now;
        let mut power: SYSTEM_POWER_STATUS = zeroed();
        if !check() && self.opts.full && now >= self.coverage_check {
            self.coverage_check = now + Duration::from_millis(350);
            self.covered = scene.views.iter().all(|(_, r)| full(*r));
        }
        let pause = self.manual
            || self.locked
            || (!check()
                && ((self.opts.battery
                    && GetSystemPowerStatus(&mut power) != 0
                    && power.ACLineStatus == 0)
                    || self.covered));
        let hidden = self.locked || self.covered;
        if !hidden {
            self.hidden_since = None;
        }
        if pause && (hidden || self.shown) {
            if self.main.released {
                return Ok(350);
            }
            if !self.paused {
                self.paused = true;
                let _ = self.main.player.Pause();
                if let Some(c) = &self.next {
                    let _ = c.player.Pause();
                }
                self.publish();
            }
            // A visible manual/battery pause must keep its last frame.
            if hidden
                && self.main.image.is_none()
                && (self.locked
                    || self.hidden_since.get_or_insert(now).elapsed() >= Duration::from_secs(25))
            {
                self.next = None;
                self.mixing = None;
                let at = self.main.position();
                self.main.resume_at = Some(at);
                self.main.release();
                self.shown = false;
                log(&format!("Sleep {at:.2}"));
                return Ok(350);
            }
            self.main.born += dt;
            if let Some(c) = &mut self.next {
                c.born += dt;
            }
            if let Some(t) = &mut self.mixing {
                *t += dt;
            }
            return Ok(500);
        }
        if self.main.released {
            let mut clip =
                Clip::new(scene, &self.opts, self.main.index).map_err(|e| e.to_string())?;
            if self.opts.exact_resume || self.manual {
                clip.resume_at = self.main.resume_at;
            } else {
                log("Wake from start");
            }
            self.main = clip;
            self.near_end = false;
            self.paused = false;
        }
        if self.paused {
            self.paused = false;
            if self.main.image.is_none() && self.main.started {
                let _ = self.main.player.Play();
            }
            if let Some(c) = &self.next {
                if c.started && c.image.is_none() {
                    let _ = c.player.Play();
                }
            }
            self.publish();
        }
        if self.main.resume_at.is_none() && !pause {
            self.main.play();
        }
        let level = if self.opts.audio { self.opts.level } else { 0. };
        if !self.main.ready() {
            if self.main.born.elapsed().as_secs() > 7 {
                self.broken.push(self.main.index);
                self.advance(scene);
                if let Some(c) = self.next.take() {
                    self.main = c;
                } else {
                    return Err(
                        "No se pudo reproducir el MP4. Prueba con video H.264 y audio AAC.".into(),
                    );
                }
            }
            return Ok(90);
        }
        if let Some(at) = self.main.resume_at.take() {
            let ticks = (at.min((self.main.duration() - 0.05).max(0.)) * 1e7) as i64;
            if ticks > 0
                && self
                    .main
                    .session
                    .SetPosition(windows::Foundation::TimeSpan { Duration: ticks })
                    .is_ok()
            {
                log(&format!("Wake {at:.2}"));
                if !pause {
                    self.main.play();
                    return Ok(32);
                }
            }
            if !pause {
                self.main.play();
            }
        }
        if !self.shown {
            self.shown = true;
            self.main.mix(1., level);

            self.publish();
        }
        if pause {
            let _ = self.main.player.Pause();
            self.paused = true;
            self.publish();
            return Ok(500);
        }
        if self.opts.paths.len() == 1 {
            return Ok(500);
        }
        let duration = self.main.duration();
        let pos = self.main.position();
        let left = (duration - pos).max(0.);
        let mut fade = self.opts.fade.min(duration * 0.4);
        // A seek or resume can temporarily report Paused even in the middle of a clip.
        let stopped = self.main.image.is_none()
            && self.main.session.PlaybackState().ok() == Some(MediaPlaybackState::Paused);
        let ended = stopped && (left <= 0.1 || (self.near_end && pos < 0.1));
        if !ended {
            self.near_end = left <= 0.6;
        }
        if !ended && stopped {
            let _ = self.main.player.Play();
        }
        if skip || left <= fade + 0.7 || ended {
            self.advance(scene);
        }
        if let Some(c) = &mut self.next {
            if c.ready() {
                fade = fade.min(c.duration() * 0.4);
            }
            if skip || left <= fade.max(0.06) || ended {
                c.play();
            }
            if c.started && !c.ready() && c.born.elapsed().as_secs() > 8 {
                self.broken.push(c.index);
                self.next = None;
                self.mixing = None;
                self.publish();
                return Ok(100);
            }
            if c.started && c.ready() {
                let t = self.mixing.get_or_insert_with(Instant::now);
                let f = if fade <= 0. {
                    1.
                } else {
                    (t.elapsed().as_secs_f64() / fade).min(1.)
                };
                let f = f * f * (3. - 2. * f);
                let (old, new) = if self.opts.effect == 2 {
                    ((1. - 2. * f).max(0.), (2. * f - 1.).max(0.))
                } else {
                    (1., f)
                };
                self.main.mix(old as f32, level * (1. - f));
                c.mix(new as f32, level * f);
                if f >= 1. {
                    self.main = self.next.take().unwrap();
                    self.near_end = false;
                    self.mixing = None;
                    self.count += 1;
                    self.publish();
                } else {
                    return Ok(32);
                }
            }
        }
        Ok(if left <= fade + 0.6 { 50 } else { 350 })
    }
}
unsafe fn wait_for_desktop(ms: u32) -> bool {
    let until = Instant::now() + Duration::from_millis(ms.into());
    let mut msg: MSG = zeroed();
    while Instant::now() < until {
        MsgWaitForMultipleObjectsEx(
            0,
            null(),
            (until - Instant::now()).as_millis() as u32 + 1,
            QS_ALLINPUT,
            MWMO_INPUTAVAILABLE,
        );
        while PeekMessageW(&mut msg, null_mut(), 0, 0, PM_REMOVE) != 0 {
            if msg.message == WM_QUIT || (msg.message == CMD && msg.wParam == 3) {
                return false;
            }
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }
    true
}
unsafe fn app(started: Instant) -> std::result::Result<(), String> {
    let test = check();
    let name = if test { "RustWall.Diagnostic" } else { CTRL };
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    let queue = CreateDispatcherQueueController(DispatcherQueueOptions {
        dwSize: size_of::<DispatcherQueueOptions>() as u32,
        threadType: DQTYPE_THREAD_CURRENT,
        apartmentType: DQTAT_COM_STA,
    })
    .map_err(|e| e.to_string())?;
    class(name);
    class("RustWall.Canvas");
    let ctrl = create(name, HWND_MESSAGE, 0, 0);
    if ctrl.is_null() {
        return Err("No se pudo iniciar el controlador".into());
    }
    WTSRegisterSessionNotification(ctrl, 0);
    let mut opts = settings();
    let auto = session::automatic() && !test;
    if auto && opts.paths.is_empty() && data().join("playlist.cfg").exists() {
        session::record(data(), started, "esperando videos");
        while opts.paths.is_empty() && started.elapsed().as_secs() < 60 {
            if !wait_for_desktop(500) {
                return Ok(());
            }
            opts = settings();
        }
    }
    if opts.paths.is_empty() {
        return Err(
            "Sin fondos disponibles. Añade un video o una imagen o comprueba su ubicación.".into(),
        );
    }
    let mut desktop = host();
    if desktop.is_none() && !test {
        session::record(data(), started, "esperando escritorio");
    }
    while desktop.is_none() && started.elapsed().as_secs() < if auto { 90 } else { 10 } {
        if !wait_for_desktop(if started.elapsed().as_secs() < 5 {
            150
        } else {
            500
        }) {
            return Ok(());
        }
        desktop = host();
    }
    let (parent, after) =
        desktop.ok_or("El escritorio de Windows no está disponible. Vuelve a aplicar el fondo.")?;
    let h = create(
        "RustWall.Canvas",
        parent,
        WS_CHILD | WS_CLIPSIBLINGS | WS_CLIPCHILDREN,
        WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOREDIRECTIONBITMAP,
    );
    if h.is_null() {
        return Err(format!("Error al crear el fondo ({})", GetLastError()));
    }
    place(h, parent, after);
    log(&format!(
        "parent={:?} previous={:?} after={after:?}",
        GetParent(h),
        GetWindow(h, GW_HWNDPREV)
    ));
    let desktop = Desktop::new(h).map_err(|e| e.to_string())?;
    let mut monitors = displays();
    let mut groups = desktop.groups(&monitors, opts)?;
    let mut visible = false;
    let mut previous = 0.;
    let mut summary = String::new();
    let mut msg: MSG = zeroed();
    let start = Instant::now();
    let mut next_update = Instant::now() + Duration::from_secs(30);
    let mut last_check = Instant::now();
    // Kick off decoding now. A long single-clip polling interval should
    // only apply after the first frame has actually been presented.
    PostMessageW(ctrl, WM_TIMER, 1, 0);
    while GetMessageW(&mut msg, null_mut(), 0, 0) > 0 {
        if msg.hwnd == ctrl && matches!(msg.message, WM_TIMER | CMD | LOCK) {
            let cmd = if msg.message == CMD { msg.wParam } else { 0 };
            if cmd == 3 {
                break;
            }
            if !test && last_check.elapsed().as_secs() >= 2 {
                last_check = Instant::now();
                updates::poll(&mut next_update);
                if IsWindow(parent) == 0 || IsWindow(h) == 0 {
                    break;
                }
                let now = displays();
                if !now.is_empty() && rows(&now) != rows(&monitors) {
                    let manual = groups[0].1.manual;
                    let locked = groups[0].1.locked;
                    place(h, parent, after);
                    groups = desktop.groups(&now, settings())?;
                    for (_, l) in &mut groups {
                        l.manual = manual;
                        l.locked = locked;
                    }
                    monitors = now;
                    summary.clear();
                }
            }
            let mut delay = 500;
            let mut ready = false;
            for (index, (scene, list)) in groups.iter_mut().enumerate() {
                if msg.message == LOCK {
                    match msg.wParam {
                        7 => list.locked = true,
                        8 => list.locked = false,
                        _ => {}
                    }
                }
                if cmd == 1 {
                    list.manual = !list.manual
                }
                if cmd == 4 {
                    list.opts.audio = !list.opts.audio;
                    if !list.main.released {
                        let _ = list.main.player.SetIsMuted(!list.opts.audio);
                    }
                    if let Some(c) = &list.next {
                        let _ = c.player.SetIsMuted(!list.opts.audio);
                    }
                    if !list.paused {
                        list.main
                            .mix(1., if list.opts.audio { list.opts.level } else { 0. });
                    }
                }
                delay = delay.min(list.step(scene, h, cmd == 2 || cmd == 100 + index)?);
                ready |= list.shown && list.main.position() > 0.;
            }
            if ready || groups.iter().all(|(_, l)| l.paused) {
                let key = groups
                    .iter()
                    .map(|(_, l)| {
                        format!(
                            "{}:{}:{}:{}",
                            l.main.index, l.paused, l.shown, l.main.released
                        )
                    })
                    .collect::<Vec<_>>()
                    .join(",");
                if key != summary {
                    let details = groups
                        .iter()
                        .map(|(s, l)| {
                            format!(
                                "{}x {} {}×{} {:.1}s {} paused={} sleeping={}",
                                s.views.len(),
                                l.name(),
                                l.main.output.0,
                                l.main.output.1,
                                l.main.position(),
                                if l.main.rate == 0 {
                                    "original".to_string()
                                } else {
                                    format!("{}fps", l.main.rate)
                                },
                                l.paused,
                                l.main.released
                            )
                        })
                        .collect::<Vec<_>>()
                        .join(" / ");

                    summary = key;
                    let mut bounds: RECT = zeroed();
                    GetWindowRect(h, &mut bounds);
                    let report = format!(
                        "{}\n{}\nCanvas {},{} {}x{}",
                        rows(&monitors),
                        details,
                        bounds.left,
                        bounds.top,
                        bounds.right - bounds.left,
                        bounds.bottom - bounds.top
                    );
                    if test {
                        log(&report)
                    } else {
                        let _ = fs::write(data().join("displays.log"), report);
                        let label = if groups.iter().all(|(_, l)| l.paused) {
                            "En pausa"
                        } else {
                            "Reproduciendo"
                        };
                        status(&format!(
                            "{} · {} · {}",
                            label,
                            if groups.len() > 1 {
                                "Por pantalla"
                            } else {
                                "Duplicado"
                            },
                            groups
                                .iter()
                                .map(|(_, l)| l.name())
                                .collect::<Vec<_>>()
                                .join(" / ")
                        ));
                    }
                }
            }
            let list = &groups[0].1;
            if !visible && ready {
                if test {
                    SetWindowPos(
                        h,
                        after,
                        -10000,
                        -10000,
                        640,
                        360,
                        SWP_NOACTIVATE | SWP_SHOWWINDOW,
                    );
                    log(&format!(
                        "Canvas visible={} Z order ok={} playback={:?}",
                        IsWindowVisible(h),
                        GetWindow(h, GW_HWNDPREV) == after,
                        list.main.session.PlaybackState().ok().map(|s| s.0)
                    ));
                } else {
                    SetWindowPos(
                        h,
                        after,
                        0,
                        0,
                        0,
                        0,
                        SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW,
                    );
                }
                visible = true;
                if !test {
                    session::record(data(), started, "video visible");
                }
            }
            if test
                && ready
                && groups.iter().any(|(_, l)| l.main.image.is_some())
                && groups
                    .iter()
                    .all(|(_, l)| l.opts.paths.len() == 1 && l.shown)
            {
                log("PASS STILL");
                break;
            }
            if test && list.opts.paths.len() == 1 {
                let pos = list.main.position();
                if previous > 2.
                    && pos < previous
                    && groups
                        .iter()
                        .all(|(_, l)| l.shown && l.main.position() > 0.)
                {
                    log("PASS LOOP");
                    break;
                }
                previous = pos;
            }
            let interval = if !visible && !list.paused && start.elapsed().as_secs() < 3 {
                delay.min(16)
            } else {
                delay
            };
            SetTimer(ctrl, 1, interval, None);
            if test {
                if list.count >= 2 {
                    log("PASS");
                    break;
                }
                if start.elapsed().as_secs()
                    > if list.opts.paths.iter().any(|f| still::is_image(f)) {
                        45
                    } else {
                        13
                    }
                {
                    return Err(format!(
                        "Timeout, position={}, duration={}",
                        list.main.position(),
                        list.main.duration()
                    ));
                }
            }
        } else {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }
    let lost = IsWindow(parent) == 0 || IsWindow(h) == 0;
    KillTimer(ctrl, 1);
    WTSUnRegisterSessionNotification(ctrl);
    drop(groups);
    drop(desktop);
    DestroyWindow(h);
    DestroyWindow(ctrl);
    drop(queue);
    if lost && auto {
        return Err("Windows ha reiniciado el escritorio".into());
    }
    if !test {
        status("Fondo detenido");
    }
    Ok(())
}
fn main() {
    if env::args().any(|a| a == "--screens") {
        unsafe {
            SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            let _ = fs::write(data().join("screens.txt"), rows(&displays()));
        }
        return;
    }
    let started = Instant::now();
    if !check() {
        unsafe {
            let other = FindWindowExW(HWND_MESSAGE, null_mut(), w(CTRL).as_ptr(), null());
            if env::args().any(|a| a == "--exit") {
                if !other.is_null() {
                    PostMessageW(other, CMD, 3, 0);
                }
                return;
            }
            if !other.is_null() || !session::enter("RustWall") {
                return;
            }
        }
        session::record(data(), started, "iniciando");
    }
    let mut result = unsafe { app(started) };
    // A canvas can disappear when Explorer rebuilds the desktop during login.
    // A fresh STA also gets a fresh dispatcher queue and no stale WM_QUIT.
    for _ in 0..2 {
        if check()
            || !session::automatic()
            || started.elapsed().as_secs() >= 90
            || !matches!(&result,Err(s) if s=="Windows ha reiniciado el escritorio")
        {
            break;
        }
        std::thread::sleep(Duration::from_millis(250));
        result = std::thread::spawn(move || unsafe { app(started) })
            .join()
            .unwrap();
    }
    if let Err(e) = result {
        if check() {
            log(&format!("ERROR {e}"))
        } else {
            session::record(data(), started, &e);
            status(&e)
        }
    }
}

// Legacy 1:1 profiles (3) must also cover the monitor for low resolution sources.
fn screen_stretch(mode: usize) -> CompositionStretch {
    match mode {
        1 => CompositionStretch::Uniform,
        2 => CompositionStretch::Fill,
        _ => CompositionStretch::UniformToFill,
    }
}

#[test]
fn cover_default_and_legacy_profiles() {
    for mode in [0, 3] {
        assert!(screen_stretch(mode) == CompositionStretch::UniformToFill);
    }
    assert!(screen_stretch(1) == CompositionStretch::Uniform);
    assert!(screen_stretch(2) == CompositionStretch::Fill);
}

#[test]
fn resume_preferences() {
    assert!(!parse("0 0 1 1500 0 0 1 0 24").exact_resume);
    let cfg = parse("0 0 1 1500 0 0 1 0 12 1");
    assert!(cfg.exact_resume && cfg.full);
    assert_eq!(cfg.rate, 12);
}
