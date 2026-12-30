#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use rusty_core::{AppConfig, NetworkRule, RustyAdblockEngine, slugify};
use rusty_core::config::wildcard_match;
use rusty_core::packager::decode_data_url_to_rgba;
use serde::{Deserialize, Serialize};
use std::cell::RefCell;
use std::path::PathBuf;
use std::sync::Arc;
use tao::{
    dpi::{LogicalSize, PhysicalPosition},
    event::{Event, WindowEvent},
    event_loop::{ControlFlow, EventLoopBuilder, EventLoopProxy},
    window::{Fullscreen, Icon, WindowBuilder},
};
use wry::{WebContext, WebView, WebViewBuilder};
#[cfg(windows)]
use wry::WebViewExtWindows;
#[cfg(windows)]
use tao::platform::windows::WindowExtWindows;

const LOW_MEM_FLAGS: &str = "--process-per-site --enable-features=CalculateNativeWinOcclusion --disable-extensions --disable-background-networking --disable-sync --disable-default-apps --disable-component-update --disable-features=BackForwardCache,Translate,OptimizationHints,MediaRouter,InterestFeedContentSuggestions,AutofillServerCommunication,AudioServiceOutOfProcess";

#[cfg(windows)]
const IDM_SETTINGS: usize = 0x5100;
#[cfg(windows)]
const IDM_PIP: usize = 0x5110;
#[cfg(windows)]
const IDM_FULLSCREEN: usize = 0x5120;

#[derive(Debug, Clone)]
pub enum UserEvent {
    OpenSettings,
    TogglePip,
    ToggleFullscreen,
    ExitFullscreen,
    HtmlFullscreenChanged { fullscreen: bool },
    TitleChanged(String),
    UrlChanged(String),
    Crashed,
    SponsorBlockData { video_id: String, json: String },
    Settings(SettingsIpc),
    AnalyticsTick,
    GrantBonusTime,
    CloseApp,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(tag = "cmd", rename_all = "snake_case")]
pub enum SettingsIpc {
    SetTheme { theme: String },
    SetZoom { zoom: f64 },
    ClearBrowsingData,
    CloseSettings,
    DragSettings,
    SettingsReady,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(tag = "cmd", rename_all = "snake_case")]
enum ContentIpc {
    SponsorblockFetch { video_id: String },
    Shortcut { action: String },
    GrantBonus,
    CloseApp,
}

fn default_theme() -> String {
    "system".to_string()
}

fn default_zoom() -> f64 {
    1.0
}

#[derive(Debug, Clone, Serialize, Deserialize)]
struct SavedWindowState {
    x: i32,
    y: i32,
    width: u32,
    height: u32,
    maximized: bool,
    #[serde(default = "default_theme")]
    theme: String,
    #[serde(default = "default_zoom")]
    zoom: f64,
}

fn rusty_base_dir() -> PathBuf {
    let base = std::env::var("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(|_| std::env::temp_dir());
    let dir = base.join("RustyWeb");
    let _ = std::fs::create_dir_all(&dir);
    dir
}

fn shared_engine_dir() -> PathBuf {
    let dir = rusty_base_dir().join("SharedEngine");
    let _ = std::fs::create_dir_all(&dir);
    dir
}

fn profile_engine_dir(profile_id: &str) -> PathBuf {
    if profile_id.is_empty() || profile_id == "default" {
        return shared_engine_dir();
    }
    let safe = slugify(profile_id);
    let dir = rusty_base_dir().join("Profiles").join(safe);
    let _ = std::fs::create_dir_all(&dir);
    dir
}

#[derive(Debug, Clone, Serialize, Deserialize)]
struct DataProfile {
    id: String,
    name: String,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
struct ProfileStore {
    #[serde(default)]
    profiles: Vec<DataProfile>,
}

fn load_profiles() -> Vec<DataProfile> {
    let mut list = vec![DataProfile {
        id: "default".to_string(),
        name: "Standaard".to_string(),
    }];
    let path = rusty_base_dir().join("profiles.json");
    if let Ok(raw) = std::fs::read_to_string(path) {
        if let Ok(store) = serde_json::from_str::<ProfileStore>(&raw) {
            for p in store.profiles {
                if !p.id.is_empty() && p.id != "default" && list.iter().all(|x| x.id != p.id) {
                    list.push(p);
                }
            }
        }
    }
    list
}

fn unix_now_secs() -> u64 {
    std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0)
}

fn today_key() -> String {
    // Howard Hinnant's civil-from-days algorithm (UTC date YYYY-MM-DD)
    let secs = unix_now_secs() as i64;
    let z = secs.div_euclid(86_400) + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let doe = (z - era * 146_097) as u64;
    let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146_096) / 365;
    let y = yoe as i64 + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = doy - (153 * mp + 2) / 5 + 1;
    let m = if mp < 10 { mp + 3 } else { mp - 9 };
    let yr = if m <= 2 { y + 1 } else { y };
    format!("{yr:04}-{m:02}-{d:02}")
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
struct AppAnalyticsEntry {
    #[serde(default)]
    name: String,
    #[serde(default)]
    total_seconds: u64,
    #[serde(default)]
    open_count: u64,
    #[serde(default)]
    last_opened_unix: u64,
    #[serde(default)]
    daily_limit_minutes: u32,
    #[serde(default)]
    bonus_date: String,
    #[serde(default)]
    bonus_minutes: u32,
    #[serde(default)]
    daily_seconds: std::collections::HashMap<String, u64>,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
struct AnalyticsStore {
    #[serde(default)]
    apps: std::collections::HashMap<String, AppAnalyticsEntry>,
}

fn analytics_path() -> PathBuf {
    rusty_base_dir().join("analytics.json")
}

fn load_analytics() -> AnalyticsStore {
    let p = analytics_path();
    std::fs::read_to_string(p)
        .ok()
        .and_then(|raw| serde_json::from_str(&raw).ok())
        .unwrap_or_default()
}

fn save_analytics(store: &AnalyticsStore) {
    if let Ok(json) = serde_json::to_string_pretty(store) {
        let _ = std::fs::write(analytics_path(), json);
    }
}

fn record_app_open(slug: &str, name: &str) {
    let mut store = load_analytics();
    let entry = store.apps.entry(slug.to_string()).or_default();
    entry.name = name.to_string();
    entry.open_count = entry.open_count.saturating_add(1);
    entry.last_opened_unix = unix_now_secs();
    save_analytics(&store);
}

fn add_analytics_seconds(slug: &str, name: &str, delta: u64) -> (u64, u32) {
    let mut store = load_analytics();
    let today = today_key();
    let entry = store.apps.entry(slug.to_string()).or_default();
    entry.name = name.to_string();
    entry.total_seconds = entry.total_seconds.saturating_add(delta);
    let today_secs = entry.daily_seconds.entry(today.clone()).or_insert(0);
    *today_secs = today_secs.saturating_add(delta);
    let secs_today = *today_secs;
    let bonus = if entry.bonus_date == today { entry.bonus_minutes } else { 0 };
    let limit = if entry.daily_limit_minutes > 0 {
        entry.daily_limit_minutes.saturating_add(bonus)
    } else {
        0
    };
    save_analytics(&store);
    (secs_today, limit)
}

fn grant_bonus_minutes(slug: &str, extra: u32) {
    let mut store = load_analytics();
    let today = today_key();
    let entry = store.apps.entry(slug.to_string()).or_default();
    if entry.bonus_date != today {
        entry.bonus_date = today;
        entry.bonus_minutes = extra;
    } else {
        entry.bonus_minutes = entry.bonus_minutes.saturating_add(extra);
    }
    save_analytics(&store);
}

fn show_screen_time_overlay(webview: &WebView, app_name: &str, limit_min: u32) {
    let name_json = serde_json::to_string(app_name).unwrap_or_else(|_| "\"App\"".into());
    let js = format!(
        r#"(() => {{
  if (document.getElementById('__mica-screentime-overlay')) return;
  const ov = document.createElement('div');
  ov.id = '__mica-screentime-overlay';
  ov.style.cssText = 'position:fixed;inset:0;z-index:2147483647;background:rgba(18,18,22,0.92);backdrop-filter:blur(18px);display:flex;align-items:center;justify-content:center;font-family:"Segoe UI Variable","Segoe UI",system-ui,sans-serif;color:#f5f5f7;';
  ov.innerHTML = `<div style="max-width:380px;padding:32px 28px;border-radius:14px;background:rgba(255,255,255,0.06);border:1px solid rgba(255,255,255,0.12);text-align:center;">
    <div style="font-size:20px;font-weight:600;margin-bottom:8px;">Dagelijkse schermtijd bereikt</div>
    <div style="font-size:13.5px;color:#b4b4be;margin-bottom:22px;line-height:1.45;">Je hebt je limiet van <b>${{{limit_min}}} min</b> voor <b>${{{name_json}}}</b> bereikt.</div>
    <div style="display:flex;gap:10px;justify-content:center;">
      <button id="__mica-st-bonus" style="padding:9px 16px;border-radius:8px;border:1px solid rgba(255,255,255,0.14);background:rgba(255,255,255,0.09);color:#fff;font-size:13px;font-weight:500;cursor:pointer;">+15 min extra</button>
      <button id="__mica-st-close" style="padding:9px 16px;border-radius:8px;border:none;background:#60cdff;color:#101418;font-size:13px;font-weight:600;cursor:pointer;">App sluiten</button>
    </div>
  </div>`;
  (document.documentElement || document.body).appendChild(ov);
  document.getElementById('__mica-st-bonus').onclick = () => {{ ov.remove(); window.ipc.postMessage(JSON.stringify({{ cmd: 'grant_bonus' }})); }};
  document.getElementById('__mica-st-close').onclick = () => {{ window.ipc.postMessage(JSON.stringify({{ cmd: 'close_app' }})); }};
}})();"#
    );
    let _ = webview.evaluate_script(&js);
}

#[derive(Debug, Clone, Deserialize)]
#[serde(tag = "cmd", rename_all = "snake_case")]
enum PickerIpc {
    Ready,
    Select { id: String },
    Cancel,
}

#[derive(Debug, Clone)]
enum PickerEvent {
    Msg(PickerIpc),
}

fn pick_profile_modal(app_name: &str, profiles: &[DataProfile], icon: Option<Icon>) -> Option<String> {
    use tao::platform::run_return::EventLoopExtRunReturn;
    let mut el = EventLoopBuilder::<PickerEvent>::with_user_event().build();
    let proxy = el.create_proxy();

    let mut wb = WindowBuilder::new()
        .with_title(format!("{app_name} — Profiel"))
        .with_inner_size(LogicalSize::new(420.0, 340.0))
        .with_resizable(false);
    if let Some(ic) = icon {
        wb = wb.with_window_icon(Some(ic));
    }
    let win = wb.build(&el).ok()?;

    if let Some(monitor) = win.current_monitor().or_else(|| win.primary_monitor()) {
        let ms = monitor.size();
        let ws = win.outer_size();
        let x = monitor.position().x + ((ms.width as i32 - ws.width as i32) / 2);
        let y = monitor.position().y + ((ms.height as i32 - ws.height as i32) / 2);
        win.set_outer_position(PhysicalPosition::new(x, y));
    }

    let mut ctx = WebContext::new(Some(shared_engine_dir()));
    let html = include_str!("profile_picker.html");
    let wv = WebViewBuilder::with_web_context(&mut ctx)
        .with_html(html)
        .with_ipc_handler(move |req| {
            if let Ok(msg) = serde_json::from_str::<PickerIpc>(req.body()) {
                let _ = proxy.send_event(PickerEvent::Msg(msg));
            }
        })
        .build(&win)
        .ok()?;

    let profiles_json = serde_json::to_string(profiles).unwrap_or_else(|_| "[]".into());
    let name_json = serde_json::to_string(app_name).unwrap_or_else(|_| "\"App\"".into());
    let mut chosen: Option<String> = None;

    el.run_return(|event, _, control_flow| {
        *control_flow = ControlFlow::Wait;
        match event {
            Event::WindowEvent { event: WindowEvent::CloseRequested, .. } => {
                *control_flow = ControlFlow::Exit;
            }
            Event::UserEvent(PickerEvent::Msg(msg)) => match msg {
                PickerIpc::Ready => {
                    let js = format!(
                        "window.__micaProfilePickerInit && window.__micaProfilePickerInit({name_json}, {profiles_json});"
                    );
                    let _ = wv.evaluate_script(&js);
                }
                PickerIpc::Select { id } => {
                    chosen = Some(id);
                    *control_flow = ControlFlow::Exit;
                }
                PickerIpc::Cancel => {
                    *control_flow = ControlFlow::Exit;
                }
            },
            _ => {}
        }
    });

    chosen
}

struct ActiveAppGuard(PathBuf);

impl ActiveAppGuard {
    fn acquire() -> Self {
        let dir = rusty_base_dir().join("Active");
        let _ = std::fs::create_dir_all(&dir);
        let path = dir.join(format!("{}.lock", std::process::id()));
        let _ = std::fs::write(&path, std::process::id().to_string());
        Self(path)
    }
}

impl Drop for ActiveAppGuard {
    fn drop(&mut self) {
        let _ = std::fs::remove_file(&self.0);
    }
}

fn load_config() -> AppConfig {
    if let Ok(exe) = std::env::current_exe() {
        if let Some(dir) = exe.parent() {
            let cfg_path = dir.join("app-config.json");
            if cfg_path.exists() {
                if let Ok(cfg) = AppConfig::load_from_file(&cfg_path) {
                    return cfg;
                }
            }
        }
    }
    AppConfig::default()
}

fn state_file_path(app_name: &str) -> PathBuf {
    let dir = rusty_base_dir().join("State");
    let _ = std::fs::create_dir_all(&dir);
    dir.join(format!("{}.json", slugify(app_name)))
}

fn load_window_state(app_name: &str) -> Option<SavedWindowState> {
    let text = std::fs::read_to_string(state_file_path(app_name)).ok()?;
    serde_json::from_str(&text).ok()
}

fn save_window_state(app_name: &str, state: &SavedWindowState) {
    if let Ok(json) = serde_json::to_string_pretty(state) {
        let _ = std::fs::write(state_file_path(app_name), json);
    }
}

fn persist_state(
    app_name: &str,
    window: &tao::window::Window,
    theme: &str,
    zoom: f64,
) {
    let s = window.scale_factor();
    let pos = window.outer_position().unwrap_or(PhysicalPosition::new(100, 100));
    let sz = window.inner_size();
    save_window_state(
        app_name,
        &SavedWindowState {
            x: pos.x,
            y: pos.y,
            width: (sz.width as f64 / s).round() as u32,
            height: (sz.height as f64 / s).round() as u32,
            maximized: window.is_maximized(),
            theme: theme.to_string(),
            zoom,
        },
    );
}

fn parse_hex_rgb(hex: &str) -> (u8, u8, u8) {
    let h = hex.trim().trim_start_matches('#');
    if h.len() == 6 {
        let r = u8::from_str_radix(&h[0..2], 16).unwrap_or(17);
        let g = u8::from_str_radix(&h[2..4], 16).unwrap_or(17);
        let b = u8::from_str_radix(&h[4..6], 16).unwrap_or(20);
        (r, g, b)
    } else {
        (17, 17, 20)
    }
}

#[cfg(windows)]
fn is_windows_light_mode() -> bool {
    use windows::Win32::System::Registry::{HKEY_CURRENT_USER, RRF_RT_REG_DWORD, RegGetValueW};
    use windows::core::HSTRING;

    let subkey = HSTRING::from("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize");
    let value = HSTRING::from("AppsUseLightTheme");
    let mut data: u32 = 0;
    let mut data_size: u32 = std::mem::size_of::<u32>() as u32;
    let status = unsafe {
        RegGetValueW(
            HKEY_CURRENT_USER,
            &subkey,
            &value,
            RRF_RT_REG_DWORD,
            None,
            Some(&mut data as *mut u32 as *mut _),
            Some(&mut data_size),
        )
    };
    status.is_ok() && data == 1
}

#[cfg(windows)]
fn read_windows_accent_hex(is_light: bool) -> String {
    use windows::Win32::System::Registry::{
        HKEY_CURRENT_USER, RRF_RT_REG_BINARY, RRF_RT_REG_DWORD, RegGetValueW,
    };
    use windows::core::HSTRING;

    // 1. WinUI 3 AccentPalette (32 bytes = 8 RGBA swatches; idx 1 = AccentLight2 for dark mode, idx 4 = AccentDark1 for light mode)
    let pal_key = HSTRING::from("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Accent");
    let pal_val = HSTRING::from("AccentPalette");
    let mut palette = [0u8; 32];
    let mut pal_size: u32 = palette.len() as u32;
    let pal_ok = unsafe {
        RegGetValueW(
            HKEY_CURRENT_USER,
            &pal_key,
            &pal_val,
            RRF_RT_REG_BINARY,
            None,
            Some(palette.as_mut_ptr() as *mut _),
            Some(&mut pal_size),
        )
    };
    if pal_ok.is_ok() && pal_size >= 20 {
        let off = if is_light { 16 } else { 4 };
        return format!("#{:02X}{:02X}{:02X}", palette[off], palette[off + 1], palette[off + 2]);
    }

    // 2. Fallback: Explorer\Accent\AccentColorMenu or DWM\AccentColor (0xAABBGGRR)
    for (sk, vn) in [
        ("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Accent", "AccentColorMenu"),
        ("Software\\Microsoft\\Windows\\DWM", "AccentColor"),
    ] {
        let subkey = HSTRING::from(sk);
        let value = HSTRING::from(vn);
        let mut data: u32 = 0;
        let mut data_size: u32 = std::mem::size_of::<u32>() as u32;
        let status = unsafe {
            RegGetValueW(
                HKEY_CURRENT_USER,
                &subkey,
                &value,
                RRF_RT_REG_DWORD,
                None,
                Some(&mut data as *mut u32 as *mut _),
                Some(&mut data_size),
            )
        };
        if status.is_ok() && data != 0 {
            let r = (data & 0xFF) as u8;
            let g = ((data >> 8) & 0xFF) as u8;
            let b = ((data >> 16) & 0xFF) as u8;
            return format!("#{r:02X}{g:02X}{b:02X}");
        }
    }

    "#60CDFF".to_string()
}

#[cfg(windows)]
fn set_webview_transparent_bg(webview: &WebView) {
    use webview2_com::Microsoft::Web::WebView2::Win32::{
        COREWEBVIEW2_COLOR, ICoreWebView2Controller2,
    };
    use windows::core::Interface;

    let controller = webview.controller();
    if let Ok(c2) = controller.cast::<ICoreWebView2Controller2>() {
        let transparent = COREWEBVIEW2_COLOR { A: 0, R: 0, G: 0, B: 0 };
        let _ = unsafe { c2.SetDefaultBackgroundColor(transparent) };
    }
}

#[cfg(windows)]
fn apply_settings_mica(hwnd_raw: isize, theme: &str) -> bool {
    use windows::Win32::Foundation::{BOOL, HWND};
    use windows::Win32::Graphics::Dwm::{
        DWMSBT_MAINWINDOW, DWMWA_SYSTEMBACKDROP_TYPE, DWMWA_USE_IMMERSIVE_DARK_MODE,
        DwmExtendFrameIntoClientArea, DwmSetWindowAttribute,
    };
    use windows::Win32::UI::Controls::MARGINS;

    let is_light = match theme {
        "light" => true,
        "dark" => false,
        _ => is_windows_light_mode(),
    };
    let dark_mode = BOOL(if is_light { 0 } else { 1 });
    let backdrop: u32 = DWMSBT_MAINWINDOW.0 as u32;
    let margins = MARGINS {
        cxLeftWidth: -1,
        cxRightWidth: -1,
        cyTopHeight: -1,
        cyBottomHeight: -1,
    };

    unsafe {
        let hwnd = HWND(hwnd_raw as *mut _);
        let _ = DwmSetWindowAttribute(
            hwnd,
            DWMWA_USE_IMMERSIVE_DARK_MODE,
            &dark_mode as *const _ as *const _,
            std::mem::size_of::<BOOL>() as u32,
        );
        let _ = DwmSetWindowAttribute(
            hwnd,
            DWMWA_SYSTEMBACKDROP_TYPE,
            &backdrop as *const _ as *const _,
            std::mem::size_of::<u32>() as u32,
        );
        let _ = DwmExtendFrameIntoClientArea(hwnd, &margins);
    }
    is_light
}

#[cfg(windows)]
fn apply_native_caption_theme(hwnd_raw: isize, config: &AppConfig, theme: &str) {
    use windows::Win32::Foundation::{BOOL, HWND};
    use windows::Win32::Graphics::Dwm::{
        DWMWA_CAPTION_COLOR, DWMWA_USE_IMMERSIVE_DARK_MODE, DwmSetWindowAttribute,
    };

    let is_light = match theme {
        "light" => true,
        "dark" => false,
        _ => is_windows_light_mode(),
    };
    let dark_mode = BOOL(if is_light { 0 } else { 1 });
    let bg_hex = if is_light {
        &config.topbar.bg_color_light
    } else {
        &config.topbar.bg_color_dark
    };
    let (r, g, b) = parse_hex_rgb(bg_hex);
    let colorref: u32 = (r as u32) | ((g as u32) << 8) | ((b as u32) << 16);

    unsafe {
        let hwnd = HWND(hwnd_raw as *mut _);
        let _ = DwmSetWindowAttribute(
            hwnd,
            DWMWA_USE_IMMERSIVE_DARK_MODE,
            &dark_mode as *const _ as *const _,
            std::mem::size_of::<BOOL>() as u32,
        );
        let _ = DwmSetWindowAttribute(
            hwnd,
            DWMWA_CAPTION_COLOR,
            &colorref as *const _ as *const _,
            std::mem::size_of::<u32>() as u32,
        );
    }
}

#[cfg(windows)]
thread_local! {
    static ORIG_WNDPROC: RefCell<isize> = const { RefCell::new(0) };
    static SYS_PROXY: RefCell<Option<EventLoopProxy<UserEvent>>> = const { RefCell::new(None) };
}

#[cfg(windows)]
unsafe extern "system" fn sys_menu_subclass(
    hwnd: windows::Win32::Foundation::HWND,
    msg: u32,
    wparam: windows::Win32::Foundation::WPARAM,
    lparam: windows::Win32::Foundation::LPARAM,
) -> windows::Win32::Foundation::LRESULT {
    use windows::Win32::UI::WindowsAndMessaging::{CallWindowProcW, WM_SYSCOMMAND};

    if msg == WM_SYSCOMMAND {
        let cmd = wparam.0 & 0xFFF0;
        if cmd == IDM_SETTINGS {
            SYS_PROXY.with(|cell| {
                if let Some(ref p) = *cell.borrow() {
                    let _ = p.send_event(UserEvent::OpenSettings);
                }
            });
            return windows::Win32::Foundation::LRESULT(0);
        } else if cmd == IDM_PIP {
            SYS_PROXY.with(|cell| {
                if let Some(ref p) = *cell.borrow() {
                    let _ = p.send_event(UserEvent::TogglePip);
                }
            });
            return windows::Win32::Foundation::LRESULT(0);
        } else if cmd == IDM_FULLSCREEN {
            SYS_PROXY.with(|cell| {
                if let Some(ref p) = *cell.borrow() {
                    let _ = p.send_event(UserEvent::ToggleFullscreen);
                }
            });
            return windows::Win32::Foundation::LRESULT(0);
        }
    }
    let orig = ORIG_WNDPROC.with(|c| *c.borrow());
    let proc_fn: unsafe extern "system" fn(
        windows::Win32::Foundation::HWND,
        u32,
        windows::Win32::Foundation::WPARAM,
        windows::Win32::Foundation::LPARAM,
    ) -> windows::Win32::Foundation::LRESULT = std::mem::transmute(orig);
    CallWindowProcW(Some(proc_fn), hwnd, msg, wparam, lparam)
}

#[cfg(windows)]
fn install_system_menu_settings_item(
    hwnd_raw: isize,
    proxy: EventLoopProxy<UserEvent>,
    pip_enabled: bool,
    fullscreen_enabled: bool,
) {
    use windows::Win32::Foundation::HWND;
    use windows::Win32::UI::WindowsAndMessaging::{
        AppendMenuW, GWLP_WNDPROC, GetSystemMenu, MF_SEPARATOR, MF_STRING, SetWindowLongPtrW,
    };
    use windows::core::HSTRING;

    unsafe {
        let hwnd = HWND(hwnd_raw as *mut _);
        let hmenu = GetSystemMenu(hwnd, false);
        if !hmenu.0.is_null() {
            let _ = AppendMenuW(hmenu, MF_SEPARATOR, 0, None);
            if pip_enabled {
                let pip_label = HSTRING::from("Picture-in-Picture\tCtrl+Shift+P");
                let _ = AppendMenuW(hmenu, MF_STRING, IDM_PIP, &pip_label);
            }
            if fullscreen_enabled {
                let fs_label = HSTRING::from("Volledig scherm\tF11");
                let _ = AppendMenuW(hmenu, MF_STRING, IDM_FULLSCREEN, &fs_label);
            }
            let label = HSTRING::from("Instellingen\tCtrl+,");
            let _ = AppendMenuW(hmenu, MF_STRING, IDM_SETTINGS, &label);
        }
        SYS_PROXY.with(|c| *c.borrow_mut() = Some(proxy));
        let prev = SetWindowLongPtrW(hwnd, GWLP_WNDPROC, sys_menu_subclass as *const () as isize);
        ORIG_WNDPROC.with(|c| *c.borrow_mut() = prev);
    }
}

#[cfg(windows)]
fn acquire_single_instance(app_name: &str) -> Option<isize> {
    use windows::Win32::Foundation::{ERROR_ALREADY_EXISTS, GetLastError};
    use windows::Win32::System::Threading::CreateMutexW;
    use windows::Win32::UI::WindowsAndMessaging::{
        FindWindowW, SW_RESTORE, SetForegroundWindow, ShowWindow,
    };
    use windows::core::HSTRING;

    let mutex_name = HSTRING::from(format!("Local\\RustyWeb_Instance_{}", slugify(app_name)));
    let handle = unsafe { CreateMutexW(None, true, &mutex_name) }.ok()?;
    if unsafe { GetLastError() } == ERROR_ALREADY_EXISTS {
        let title_h = HSTRING::from(app_name);
        if let Ok(hwnd) = unsafe { FindWindowW(None, &title_h) } {
            if !hwnd.0.is_null() {
                unsafe {
                    let _ = ShowWindow(hwnd, SW_RESTORE);
                    let _ = SetForegroundWindow(hwnd);
                }
            }
        }
        return None;
    }
    Some(handle.0 as isize)
}

#[cfg(windows)]
fn ensure_render_host() {
    use std::os::windows::process::CommandExt;
    use windows::Win32::Foundation::{CloseHandle, WAIT_OBJECT_0};
    use windows::Win32::System::Threading::{
        CreateEventW, OpenMutexW, SYNCHRONIZATION_SYNCHRONIZE, WaitForSingleObject,
    };
    use windows::core::HSTRING;

    const CREATE_NO_WINDOW: u32 = 0x0800_0000;
    let host_exe = rusty_base_dir().join("RustyWebRender.exe");
    if !host_exe.exists() {
        return;
    }
    let mutex_name = HSTRING::from("Local\\RustyWeb_RenderHost");
    if let Ok(m) = unsafe { OpenMutexW(SYNCHRONIZATION_SYNCHRONIZE, false, &mutex_name) } {
        unsafe { let _ = CloseHandle(m); }
        return;
    }
    let evt_name = HSTRING::from("Local\\RustyWeb_RenderReady");
    let evt = unsafe { CreateEventW(None, true, false, &evt_name) }.ok();
    let _ = std::process::Command::new(&host_exe)
        .creation_flags(CREATE_NO_WINDOW)
        .spawn();
    if let Some(h) = evt {
        unsafe {
            let res = WaitForSingleObject(h, 1200);
            let _ = res == WAIT_OBJECT_0;
            let _ = CloseHandle(h);
        }
    }
}

#[cfg(windows)]
fn open_in_default_browser(url: &str) {
    use windows::Win32::UI::Shell::ShellExecuteW;
    use windows::Win32::UI::WindowsAndMessaging::SW_SHOWNORMAL;
    use windows::core::HSTRING;

    unsafe {
        let _ = ShellExecuteW(
            None,
            &HSTRING::from("open"),
            &HSTRING::from(url),
            None,
            None,
            SW_SHOWNORMAL,
        );
    }
}

fn extract_domain(url: &str) -> Option<String> {
    let rest = url
        .trim()
        .strip_prefix("https://")
        .or_else(|| url.trim().strip_prefix("http://"))?;
    let host_port = rest.split('/').next()?.split('?').next()?;
    let host = host_port.split(':').next()?.to_lowercase();
    let stripped = host.strip_prefix("www.").unwrap_or(&host);
    if stripped.is_empty() { None } else { Some(stripped.to_string()) }
}

fn is_oauth_or_same_site(base_domain: &Option<String>, nav_url: &str) -> bool {
    let Some(base) = base_domain else { return true; };
    let Some(target) = extract_domain(nav_url) else { return true; };
    if target == *base || target.ends_with(&format!(".{base}")) {
        return true;
    }
    let auth_domains = [
        "google.com", "accounts.google.com", "googleusercontent.com",
        "microsoft.com", "microsoftonline.com", "live.com",
        "apple.com", "github.com", "facebook.com", "auth0.com",
    ];
    auth_domains.iter().any(|d| target == *d || target.ends_with(&format!(".{d}")))
}

fn build_injection_script(config: &AppConfig, adblock: Option<&RustyAdblockEngine>) -> String {
    let mut parts = Vec::new();

    // Universele sneltoetsen (Ctrl+,, F5, Ctrl+R, F11, Esc, Alt+Left/Right, Ctrl+/-/0)
    parts.push(
        r#"(function() {
  window.addEventListener('keydown', (e) => {
    const key = e.key;
    if (e.ctrlKey && key === ',') {
      e.preventDefault();
      window.ipc && window.ipc.postMessage(JSON.stringify({ cmd: 'shortcut', action: 'open_settings' }));
    } else if (key === 'F5' || (e.ctrlKey && key.toLowerCase() === 'r')) {
      e.preventDefault();
      location.reload();
    } else if (e.ctrlKey && e.shiftKey && key.toLowerCase() === 'p') {
      e.preventDefault();
      window.ipc && window.ipc.postMessage(JSON.stringify({ cmd: 'shortcut', action: 'pip' }));
    } else if (key === 'F11') {
      e.preventDefault();
      window.ipc && window.ipc.postMessage(JSON.stringify({ cmd: 'shortcut', action: 'fullscreen' }));
    } else if (key === 'Escape') {
      window.ipc && window.ipc.postMessage(JSON.stringify({ cmd: 'shortcut', action: 'exit_fullscreen' }));
    } else if (e.altKey && key === 'ArrowLeft') {
      e.preventDefault();
      history.back();
    } else if (e.altKey && key === 'ArrowRight') {
      e.preventDefault();
      history.forward();
    } else if (e.ctrlKey && (key === '+' || key === '=')) {
      e.preventDefault();
      window.ipc && window.ipc.postMessage(JSON.stringify({ cmd: 'shortcut', action: 'zoom_in' }));
    } else if (e.ctrlKey && key === '-') {
      e.preventDefault();
      window.ipc && window.ipc.postMessage(JSON.stringify({ cmd: 'shortcut', action: 'zoom_out' }));
    } else if (e.ctrlKey && key === '0') {
      e.preventDefault();
      window.ipc && window.ipc.postMessage(JSON.stringify({ cmd: 'shortcut', action: 'zoom_reset' }));
    }
  }, true);

  window.__rustyTogglePip = async () => {
    try {
      if (document.pictureInPictureElement) {
        await document.exitPictureInPicture();
        return;
      }
      const vids = Array.from(document.querySelectorAll('video'));
      if (!vids.length) return;
      vids.sort((a, b) => (b.videoWidth * b.videoHeight) - (a.videoWidth * a.videoHeight));
      const v = vids.find((x) => !x.paused) || vids[0];
      if (v) await v.requestPictureInPicture();
    } catch {}
  };
})();"#
            .to_string(),
    );

    if let Some(engine) = adblock {
        let cosmetic = engine.cosmetic_css();
        if !cosmetic.is_empty() {
            let css_json = serde_json::to_string(&cosmetic).unwrap_or_default();
            parts.push(format!(
                r#"(function() {{
  const injectAdblockCss = () => {{
    const st = document.createElement('style');
    st.id = 'rusty-adblock-cosmetic';
    st.textContent = {css_json};
    (document.head || document.documentElement).appendChild(st);
  }};
  if (document.documentElement) injectAdblockCss();
  else document.addEventListener('DOMContentLoaded', injectAdblockCss);
}})();"#
            ));
        }
    }

    for patch in config.patches.iter().filter(|p| p.enabled) {
        let matches_json = serde_json::to_string(&patch.matches).unwrap_or_else(|_| r#"["*"]"#.to_string());
        let match_helper = format!(
            r#"(function() {{
  const patterns = {matches_json};
  const href = location.href.toLowerCase();
  const ok = !patterns.length || patterns.some(p => {{
    const pat = String(p).trim().toLowerCase();
    if (!pat || pat === '*') return true;
    const esc = pat.replace(/[.+?^${{}}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*');
    try {{ return new RegExp(esc).test(href); }} catch {{ return href.includes(pat); }}
  }});
  if (!ok) return;"#
        );

        let mut body = String::new();
        if let Some(ref css) = patch.css {
            if !css.trim().is_empty() {
                let css_json = serde_json::to_string(css).unwrap_or_default();
                let patch_id_json = serde_json::to_string(&patch.id).unwrap_or_default();
                body.push_str(&format!(
                    r#"
  const injectStyle = () => {{
    const id = 'rusty-css-' + {patch_id_json};
    let st = document.getElementById(id);
    if (!st) {{ st = document.createElement('style'); st.id = id; }}
    st.textContent = {css_json};
    (document.head || document.documentElement).appendChild(st);
  }};
  if (document.documentElement) injectStyle();
  document.addEventListener('DOMContentLoaded', injectStyle);
  window.addEventListener('load', injectStyle);"#
                ));
            }
        }
        if let Some(ref js) = patch.js {
            if !js.trim().is_empty() {
                body.push_str(&format!(
                    r#"
  try {{ {js} }} catch (e) {{ console.warn('[Rusty Patch]', e); }}"#
                ));
            }
        }
        if !body.is_empty() {
            parts.push(format!("{match_helper}{body}\n}})();"));
        }
    }

    parts.join("\n\n")
}

#[cfg(windows)]
fn attach_native_context_menu(
    webview: &WebView,
    proxy: EventLoopProxy<UserEvent>,
    pip_enabled: bool,
    fullscreen_enabled: bool,
) {
    use webview2_com::Microsoft::Web::WebView2::Win32::{
        COREWEBVIEW2_CONTEXT_MENU_ITEM_KIND_COMMAND, ICoreWebView2_11, ICoreWebView2_2,
        ICoreWebView2Environment9,
    };
    use webview2_com::{ContextMenuRequestedEventHandler, CustomItemSelectedEventHandler};
    use windows::Win32::System::Com::CoTaskMemFree;
    use windows::Win32::System::WinRT::EventRegistrationToken;
    use windows::core::{HSTRING, Interface, PWSTR};

    let controller = webview.controller();
    let Ok(core) = (unsafe { controller.CoreWebView2() }) else { return; };
    let Ok(core11) = core.cast::<ICoreWebView2_11>() else { return; };
    let env9 = core
        .cast::<ICoreWebView2_2>()
        .ok()
        .and_then(|c2| unsafe { c2.Environment() }.ok())
        .and_then(|e| e.cast::<ICoreWebView2Environment9>().ok());

    let mut token = EventRegistrationToken::default();
    let handler = ContextMenuRequestedEventHandler::create(Box::new(move |_sender, args| {
        let Some(args) = args else { return Ok(()); };
        let Ok(items) = (unsafe { args.MenuItems() }) else { return Ok(()); };

        let mut count = 0u32;
        if unsafe { items.Count(&mut count) }.is_err() {
            return Ok(());
        }

        // Strip ongewenste Edge-menu-items (native Windows 11 menu blijft intact!)
        const STRIP: &[&str] = &[
            "openLinkInNewWindow",
            "webCapture",
            "collections",
            "inspectElement",
            "saveAs",
            "print",
            "share",
            "createQrCode",
            "readAloud",
            "searchWeb",
            "moreTools",
            "saveLinkAs",
        ];
        for i in (0..count).rev() {
            if let Ok(item) = unsafe { items.GetValueAtIndex(i) } {
                let mut name_ptr = PWSTR::null();
                if unsafe { item.Name(&mut name_ptr) }.is_ok() && !name_ptr.is_null() {
                    let name = unsafe { name_ptr.to_string() }.unwrap_or_default();
                    unsafe { CoTaskMemFree(Some(name_ptr.0 as _)) };
                    if STRIP.iter().any(|s| name.eq_ignore_ascii_case(s)) {
                        let _ = unsafe { items.RemoveValueAtIndex(i) };
                    }
                }
            }
        }

        // Voeg eigen native Windows 11 items toe onderaan
        if let Some(ref env) = env9 {
            let mut new_count = 0u32;
            let _ = unsafe { items.Count(&mut new_count) };

            if pip_enabled {
                if let Ok(pip_item) = unsafe {
                    env.CreateContextMenuItem(
                        &HSTRING::from("Picture-in-Picture"),
                        None,
                        COREWEBVIEW2_CONTEXT_MENU_ITEM_KIND_COMMAND,
                    )
                } {
                    let p_tx = proxy.clone();
                    let mut t = EventRegistrationToken::default();
                    let sel = CustomItemSelectedEventHandler::create(Box::new(move |_s, _a| {
                        let _ = p_tx.send_event(UserEvent::TogglePip);
                        Ok(())
                    }));
                    let _ = unsafe { pip_item.add_CustomItemSelected(&sel, &mut t) };
                    let _ = unsafe { items.InsertValueAtIndex(new_count, &pip_item) };
                    new_count += 1;
                }
            }

            if fullscreen_enabled {
                if let Ok(fs_item) = unsafe {
                    env.CreateContextMenuItem(
                        &HSTRING::from("Volledig scherm"),
                        None,
                        COREWEBVIEW2_CONTEXT_MENU_ITEM_KIND_COMMAND,
                    )
                } {
                    let f_tx = proxy.clone();
                    let mut t = EventRegistrationToken::default();
                    let sel = CustomItemSelectedEventHandler::create(Box::new(move |_s, _a| {
                        let _ = f_tx.send_event(UserEvent::ToggleFullscreen);
                        Ok(())
                    }));
                    let _ = unsafe { fs_item.add_CustomItemSelected(&sel, &mut t) };
                    let _ = unsafe { items.InsertValueAtIndex(new_count, &fs_item) };
                    new_count += 1;
                }
            }

            if let Ok(cfg_item) = unsafe {
                env.CreateContextMenuItem(
                    &HSTRING::from("Instellingen"),
                    None,
                    COREWEBVIEW2_CONTEXT_MENU_ITEM_KIND_COMMAND,
                )
            } {
                let s_tx = proxy.clone();
                let mut t = EventRegistrationToken::default();
                let sel = CustomItemSelectedEventHandler::create(Box::new(move |_s, _a| {
                    let _ = s_tx.send_event(UserEvent::OpenSettings);
                    Ok(())
                }));
                let _ = unsafe { cfg_item.add_CustomItemSelected(&sel, &mut t) };
                let _ = unsafe { items.InsertValueAtIndex(new_count, &cfg_item) };
            }
        }
        Ok(())
    }));

    let _ = unsafe { core11.add_ContextMenuRequested(&handler, &mut token) };
}

#[cfg(windows)]
fn attach_webresource_blocker(
    webview: &WebView,
    adblock: Option<Arc<RustyAdblockEngine>>,
    block_patterns: Vec<String>,
) {
    use webview2_com::{
        Microsoft::Web::WebView2::Win32::{
            COREWEBVIEW2_WEB_RESOURCE_CONTEXT_DOCUMENT, COREWEBVIEW2_WEB_RESOURCE_CONTEXT_FETCH,
            COREWEBVIEW2_WEB_RESOURCE_CONTEXT_IMAGE, COREWEBVIEW2_WEB_RESOURCE_CONTEXT_OTHER,
            COREWEBVIEW2_WEB_RESOURCE_CONTEXT_SCRIPT,
            COREWEBVIEW2_WEB_RESOURCE_CONTEXT_XML_HTTP_REQUEST, ICoreWebView2_2,
        },
        WebResourceRequestedEventHandler,
    };
    use windows::Win32::System::Com::CoTaskMemFree;
    use windows::Win32::System::WinRT::EventRegistrationToken;
    use windows::core::{HSTRING, Interface, PWSTR};

    if adblock.is_none() && block_patterns.is_empty() {
        return;
    }
    let controller = webview.controller();
    let Ok(core) = (unsafe { controller.CoreWebView2() }) else { return; };
    let env = core.cast::<ICoreWebView2_2>().ok().and_then(|c2| unsafe { c2.Environment() }.ok());
    let filter_all = HSTRING::from("*");
    for ctx in [
        COREWEBVIEW2_WEB_RESOURCE_CONTEXT_SCRIPT,
        COREWEBVIEW2_WEB_RESOURCE_CONTEXT_XML_HTTP_REQUEST,
        COREWEBVIEW2_WEB_RESOURCE_CONTEXT_FETCH,
        COREWEBVIEW2_WEB_RESOURCE_CONTEXT_IMAGE,
        COREWEBVIEW2_WEB_RESOURCE_CONTEXT_DOCUMENT,
        COREWEBVIEW2_WEB_RESOURCE_CONTEXT_OTHER,
    ] {
        let _ = unsafe { core.AddWebResourceRequestedFilter(&filter_all, ctx) };
    }
    let mut token = EventRegistrationToken::default();
    let handler = WebResourceRequestedEventHandler::create(Box::new(move |_sender, args| {
        let Some(args) = args else { return Ok(()); };
        let Ok(req) = (unsafe { args.Request() }) else { return Ok(()); };
        let mut uri_ptr = PWSTR::null();
        if unsafe { req.Uri(&mut uri_ptr) }.is_err() || uri_ptr.is_null() {
            return Ok(());
        }
        let uri = unsafe { uri_ptr.to_string() }.unwrap_or_default();
        unsafe { CoTaskMemFree(Some(uri_ptr.0 as _)) };
        let lower = uri.to_lowercase();

        let blocked = adblock.as_ref().map(|e| e.should_block(&lower)).unwrap_or(false)
            || block_patterns.iter().any(|p| wildcard_match(&p.to_lowercase(), &lower));
        if blocked {
            if let Some(ref env) = env {
                if let Ok(resp) = unsafe {
                    env.CreateWebResourceResponse(None, 204, &HSTRING::from("No Content"), &HSTRING::from(""))
                } {
                    let _ = unsafe { args.SetResponse(&resp) };
                }
            }
        }
        Ok(())
    }));
    let _ = unsafe { core.add_WebResourceRequested(&handler, &mut token) };
}

#[cfg(windows)]
fn apply_webview_settings(webview: &WebView, low: bool) {
    use webview2_com::Microsoft::Web::WebView2::Win32::{
        COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_LOW,
        COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_NORMAL, ICoreWebView2Settings5, ICoreWebView2_19,
    };
    use windows::core::Interface;

    let controller = webview.controller();
    if let Ok(core) = unsafe { controller.CoreWebView2() } {
        if let Ok(settings) = unsafe { core.Settings() } {
            let _ = unsafe { settings.SetAreDevToolsEnabled(false) };
            let _ = unsafe { settings.SetIsStatusBarEnabled(false) };
            if let Ok(s5) = settings.cast::<ICoreWebView2Settings5>() {
                let _ = unsafe { s5.SetIsPinchZoomEnabled(false) };
            }
        }
        if let Ok(c19) = core.cast::<ICoreWebView2_19>() {
            let level = if low {
                COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_LOW
            } else {
                COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_NORMAL
            };
            let _ = unsafe { c19.SetMemoryUsageTargetLevel(level) };
        }
    }
}

#[cfg(windows)]
fn set_memory_level(webview: &WebView, low: bool) {
    use webview2_com::Microsoft::Web::WebView2::Win32::{
        COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_LOW,
        COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_NORMAL, ICoreWebView2_19,
    };
    use windows::core::Interface;

    let controller = webview.controller();
    if let Ok(core) = unsafe { controller.CoreWebView2() } {
        if let Ok(c19) = core.cast::<ICoreWebView2_19>() {
            let level = if low {
                COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_LOW
            } else {
                COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_NORMAL
            };
            let _ = unsafe { c19.SetMemoryUsageTargetLevel(level) };
        }
    }
}

#[cfg(windows)]
fn set_efficiency_mode(enable: bool) {
    use windows::Win32::System::Threading::{
        GetCurrentProcess, PROCESS_POWER_THROTTLING_CURRENT_VERSION,
        PROCESS_POWER_THROTTLING_EXECUTION_SPEED, PROCESS_POWER_THROTTLING_STATE,
        ProcessPowerThrottling, SetProcessInformation,
    };
    let state = PROCESS_POWER_THROTTLING_STATE {
        Version: PROCESS_POWER_THROTTLING_CURRENT_VERSION,
        ControlMask: PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
        StateMask: if enable { PROCESS_POWER_THROTTLING_EXECUTION_SPEED } else { 0 },
    };
    unsafe {
        let _ = SetProcessInformation(
            GetCurrentProcess(),
            ProcessPowerThrottling,
            &state as *const _ as *const _,
            std::mem::size_of::<PROCESS_POWER_THROTTLING_STATE>() as u32,
        );
    }
}

#[cfg(windows)]
fn trim_rust_working_set() {
    use windows::Win32::System::Threading::{GetCurrentProcess, SetProcessWorkingSetSize};
    unsafe {
        let _ = SetProcessWorkingSetSize(GetCurrentProcess(), usize::MAX, usize::MAX);
    }
}

#[cfg(windows)]
fn is_playing_audio(webview: &WebView) -> bool {
    use webview2_com::Microsoft::Web::WebView2::Win32::ICoreWebView2_8;
    use windows::core::Interface;

    let controller = webview.controller();
    if let Ok(core) = unsafe { controller.CoreWebView2() } {
        if let Ok(c8) = core.cast::<ICoreWebView2_8>() {
            let mut playing = windows::Win32::Foundation::BOOL(0);
            if unsafe { c8.IsDocumentPlayingAudio(&mut playing) }.is_ok() {
                return playing.as_bool();
            }
        }
    }
    false
}

#[cfg(windows)]
fn set_webview_suspended(webview: &WebView, suspend: bool) {
    use webview2_com::Microsoft::Web::WebView2::Win32::ICoreWebView2_3;
    use windows::core::Interface;

    if suspend && is_playing_audio(webview) {
        set_memory_level(webview, true);
        return;
    }
    let controller = webview.controller();
    if let Ok(core) = unsafe { controller.CoreWebView2() } {
        if let Ok(c3) = core.cast::<ICoreWebView2_3>() {
            if suspend {
                let _ = unsafe { c3.TrySuspend(None) };
            } else {
                let _ = unsafe { c3.Resume() };
            }
        }
    }
}

#[cfg(windows)]
fn apply_preferred_color_scheme(webview: &WebView, theme: &str) {
    use webview2_com::Microsoft::Web::WebView2::Win32::{
        COREWEBVIEW2_PREFERRED_COLOR_SCHEME_AUTO, COREWEBVIEW2_PREFERRED_COLOR_SCHEME_DARK,
        COREWEBVIEW2_PREFERRED_COLOR_SCHEME_LIGHT, ICoreWebView2_13,
    };
    use windows::core::Interface;

    let scheme = match theme {
        "light" => COREWEBVIEW2_PREFERRED_COLOR_SCHEME_LIGHT,
        "dark" => COREWEBVIEW2_PREFERRED_COLOR_SCHEME_DARK,
        _ => COREWEBVIEW2_PREFERRED_COLOR_SCHEME_AUTO,
    };
    let controller = webview.controller();
    if let Ok(core) = unsafe { controller.CoreWebView2() } {
        if let Ok(c13) = core.cast::<ICoreWebView2_13>() {
            if let Ok(profile) = unsafe { c13.Profile() } {
                let _ = unsafe { profile.SetPreferredColorScheme(scheme) };
            }
        }
    }
}

#[cfg(windows)]
fn clear_browsing_data(webview: &WebView) {
    use webview2_com::Microsoft::Web::WebView2::Win32::{ICoreWebView2Profile2, ICoreWebView2_13};
    use windows::core::Interface;

    let controller = webview.controller();
    if let Ok(core) = unsafe { controller.CoreWebView2() } {
        if let Ok(c13) = core.cast::<ICoreWebView2_13>() {
            if let Ok(profile) = unsafe { c13.Profile() } {
                if let Ok(p2) = profile.cast::<ICoreWebView2Profile2>() {
                    let _ = unsafe { p2.ClearBrowsingDataAll(None) };
                }
            }
        }
    }
}

#[cfg(windows)]
fn close_webview(webview: &WebView) {
    let controller = webview.controller();
    unsafe { let _ = controller.Close(); }
}

#[cfg(windows)]
fn attach_lifecycle_handlers(webview: &WebView, proxy: EventLoopProxy<UserEvent>) {
    use webview2_com::{ContainsFullScreenElementChangedEventHandler, ProcessFailedEventHandler};
    use windows::Win32::Foundation::BOOL;
    use windows::Win32::System::WinRT::EventRegistrationToken;

    let controller = webview.controller();
    let Ok(core) = (unsafe { controller.CoreWebView2() }) else { return; };

    let mut t1 = EventRegistrationToken::default();
    let fs_proxy = proxy.clone();
    let fs_h = ContainsFullScreenElementChangedEventHandler::create(Box::new(move |sender, _| {
        if let Some(c) = sender {
            let mut is_fs = BOOL(0);
            if unsafe { c.ContainsFullScreenElement(&mut is_fs) }.is_ok() {
                let _ = fs_proxy.send_event(UserEvent::HtmlFullscreenChanged {
                    fullscreen: is_fs.as_bool(),
                });
            }
        }
        Ok(())
    }));
    let _ = unsafe { core.add_ContainsFullScreenElementChanged(&fs_h, &mut t1) };

    let mut t2 = EventRegistrationToken::default();
    let pf_h = ProcessFailedEventHandler::create(Box::new(move |_, _| {
        let _ = proxy.send_event(UserEvent::Crashed);
        Ok(())
    }));
    let _ = unsafe { core.add_ProcessFailed(&pf_h, &mut t2) };
}

fn bg_color_for_theme(theme: &str) -> (u8, u8, u8, u8) {
    match theme {
        "light" => (255, 255, 255, 255),
        _ => (7, 7, 8, 255),
    }
}

fn main() {
    if std::env::var("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS").is_err() {
        std::env::set_var("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", LOW_MEM_FLAGS);
    }

    let config = load_config();
    let _active_guard = ActiveAppGuard::acquire();

    #[cfg(windows)]
    let _mutex_guard = if config.single_instance {
        match acquire_single_instance(&config.name) {
            Some(h) => Some(h),
            None => return,
        }
    } else {
        None
    };

    #[cfg(windows)]
    ensure_render_host();

    let logo_rgba = config.logo_data_url.as_deref().and_then(decode_data_url_to_rgba);
    let window_icon = logo_rgba
        .as_ref()
        .and_then(|(rgba, w, h)| Icon::from_rgba(rgba.clone(), *w, *h).ok());
    let settings_icon = window_icon.clone();

    // Determine active data profile (CLI --profile <id> > multi-profile picker > config.profile_id)
    let cli_args: Vec<String> = std::env::args().collect();
    let cli_profile = cli_args
        .iter()
        .position(|a| a == "--profile")
        .and_then(|i| cli_args.get(i + 1))
        .cloned();
    let active_profile_id = if let Some(pid) = cli_profile {
        pid
    } else if config.multi_profile_prompt {
        let profiles = load_profiles();
        if profiles.len() > 1 {
            match pick_profile_modal(&config.name, &profiles, window_icon.clone()) {
                Some(pid) => pid,
                None => return,
            }
        } else {
            config.profile_id.clone()
        }
    } else {
        config.profile_id.clone()
    };

    let event_loop = EventLoopBuilder::<UserEvent>::with_user_event().build();
    let proxy = event_loop.create_proxy();

    let loaded_state = load_window_state(&config.name);
    let mut current_theme = loaded_state.as_ref().map(|s| s.theme.clone()).unwrap_or_else(default_theme);
    let mut current_zoom = loaded_state
        .as_ref()
        .map(|s| s.zoom)
        .filter(|z| z.is_finite() && *z >= 0.5 && *z <= 2.0)
        .unwrap_or_else(default_zoom);
    let saved_state = if config.remember_window_state { loaded_state } else { None };

    // Native Windows 11 venster met echte titelbar, Snap Layouts en native animaties!
    let mut win_builder = WindowBuilder::new()
        .with_title(&config.name)
        .with_decorations(true)
        .with_min_inner_size(LogicalSize::new(640.0, 420.0));

    if let Some(ref st) = saved_state {
        win_builder = win_builder
            .with_inner_size(LogicalSize::new(st.width.max(640) as f64, st.height.max(420) as f64))
            .with_position(PhysicalPosition::new(st.x, st.y))
            .with_maximized(st.maximized);
    } else {
        win_builder = win_builder.with_inner_size(LogicalSize::new(1280.0, 820.0));
    }
    if let Some(icon) = window_icon {
        win_builder = win_builder.with_window_icon(Some(icon));
    }
    let window = win_builder.build(&event_loop).expect("Kan venster niet aanmaken");

    let pip_enabled = config.patches.iter().any(|p| p.enabled && p.id == "pip-mode")
        || config.topbar.pip_button;
    let fullscreen_enabled = config.patches.iter().any(|p| p.enabled && p.id == "fullscreen-mode")
        || config.topbar.fullscreen_button;

    #[cfg(windows)]
    {
        apply_native_caption_theme(window.hwnd() as isize, &config, &current_theme);
        install_system_menu_settings_item(window.hwnd() as isize, proxy.clone(), pip_enabled, fullscreen_enabled);
    }

    let mut web_context = WebContext::new(Some(profile_engine_dir(&active_profile_id)));
    let adblock: Option<Arc<RustyAdblockEngine>> = if config.is_rusty_adblock_enabled() {
        Some(Arc::new(RustyAdblockEngine::builtin()))
    } else {
        None
    };

    let inject_js = build_injection_script(&config, adblock.as_deref());
    let block_patterns: Vec<String> = config
        .enabled_network_rules()
        .into_iter()
        .filter_map(|r| match r {
            NetworkRule::Block { pattern } => Some(pattern.clone()),
            _ => None,
        })
        .collect();
    let nav_patterns = block_patterns.clone();
    let nav_adblock = adblock.clone();
    let ipc_proxy = proxy.clone();
    let title_proxy = proxy.clone();
    let nav_proxy = proxy.clone();
    let open_external = config.open_external_links_in_browser;
    let base_domain = extract_domain(&config.url);

    let mut builder = WebViewBuilder::with_web_context(&mut web_context)
        .with_background_color(bg_color_for_theme(&current_theme))
        .with_url(&config.url)
        .with_initialization_script(&inject_js)
        .with_ipc_handler(move |req| {
            if let Ok(msg) = serde_json::from_str::<ContentIpc>(req.body()) {
                match msg {
                    ContentIpc::SponsorblockFetch { video_id } => {
                        let tx = ipc_proxy.clone();
                        std::thread::spawn(move || {
                            let url = format!(
                                "https://sponsor.ajay.app/api/skipSegments?videoID={video_id}&categories=%5B%22sponsor%22,%22selfpromo%22,%22interaction%22,%22intro%22,%22outro%22,%22preview%22,%22music_offtopic%22,%22filler%22,%22exclusive_access%22%5D&actionTypes=%5B%22skip%22,%22mute%22,%22full%22,%22poi%22%5D"
                            );
                            if let Ok(resp) = ureq::get(&url).set("User-Agent", "RustyWeb/2.0").call() {
                                if let Ok(json) = resp.into_string() {
                                    let _ = tx.send_event(UserEvent::SponsorBlockData { video_id, json });
                                }
                            }
                        });
                    }
                    ContentIpc::Shortcut { action } => match action.as_str() {
                        "open_settings" => { let _ = ipc_proxy.send_event(UserEvent::OpenSettings); }
                        "pip" => {
                            if pip_enabled {
                                let _ = ipc_proxy.send_event(UserEvent::TogglePip);
                            }
                        }
                        "fullscreen" => { let _ = ipc_proxy.send_event(UserEvent::ToggleFullscreen); }
                        "exit_fullscreen" => { let _ = ipc_proxy.send_event(UserEvent::ExitFullscreen); }
                        "zoom_in" => { let _ = ipc_proxy.send_event(UserEvent::Settings(SettingsIpc::SetZoom { zoom: -1.0 })); }
                        "zoom_out" => { let _ = ipc_proxy.send_event(UserEvent::Settings(SettingsIpc::SetZoom { zoom: -2.0 })); }
                        "zoom_reset" => { let _ = ipc_proxy.send_event(UserEvent::Settings(SettingsIpc::SetZoom { zoom: 1.0 })); }
                        _ => {}
                    },
                    ContentIpc::GrantBonus => {
                        let _ = ipc_proxy.send_event(UserEvent::GrantBonusTime);
                    }
                    ContentIpc::CloseApp => {
                        let _ = ipc_proxy.send_event(UserEvent::CloseApp);
                    }
                }
            }
        })
        .with_document_title_changed_handler(move |title| {
            let _ = title_proxy.send_event(UserEvent::TitleChanged(title));
        })
        .with_navigation_handler(move |nav_url: String| {
            if let Some(ref engine) = nav_adblock {
                if engine.should_block(&nav_url) {
                    return false;
                }
            }
            if nav_patterns.iter().any(|p| wildcard_match(&p.to_lowercase(), &nav_url.to_lowercase())) {
                return false;
            }
            if open_external && !is_oauth_or_same_site(&base_domain, &nav_url) {
                #[cfg(windows)]
                open_in_default_browser(&nav_url);
                return false;
            }
            if nav_url.starts_with("http://") || nav_url.starts_with("https://") {
                let _ = nav_proxy.send_event(UserEvent::UrlChanged(nav_url));
            }
            true
        })
        .with_new_window_req_handler(|_| true);

    if !config.user_agent.trim().is_empty() {
        builder = builder.with_user_agent(config.user_agent.trim());
    }

    let webview = builder.build(&window).expect("Kan webview niet aanmaken");
    let _ = webview.zoom(current_zoom);
    #[cfg(windows)]
    {
        apply_webview_settings(&webview, false);
        apply_preferred_color_scheme(&webview, &current_theme);
        attach_native_context_menu(&webview, proxy.clone(), pip_enabled, fullscreen_enabled);
        attach_webresource_blocker(&webview, adblock, block_patterns);
        attach_lifecycle_handlers(&webview, proxy.clone());
    }

    let mut current_url = config.url.clone();
    let mut is_minimized = false;
    let mut is_fullscreen = false;
    let mut settings_win: Option<(tao::window::Window, WebView)> = None;
    let app_slug = slugify(&config.name);
    record_app_open(&app_slug, &config.name);
    let mut last_analytics_tick = std::time::Instant::now();
    let mut limit_overlay_shown = false;

    // Periodic analytics & screen-time limit tick (every 15 seconds)
    {
        let tick_proxy = proxy.clone();
        std::thread::spawn(move || loop {
            std::thread::sleep(std::time::Duration::from_secs(15));
            let _ = tick_proxy.send_event(UserEvent::AnalyticsTick);
        });
    }

    // Poll IPC command file written by Studio's standalone WinUI 3 AppSettingsWindow
    {
        let ipc_watch_path = rusty_base_dir().join("State").join(format!("{app_slug}.ipc.json"));
        let ipc_watch_proxy = proxy.clone();
        std::thread::spawn(move || loop {
            if ipc_watch_path.exists() {
                if let Ok(raw) = std::fs::read_to_string(&ipc_watch_path) {
                    let _ = std::fs::remove_file(&ipc_watch_path);
                    if let Ok(cmd) = serde_json::from_str::<SettingsIpc>(&raw) {
                        let _ = ipc_watch_proxy.send_event(UserEvent::Settings(cmd));
                    }
                }
            }
            std::thread::sleep(std::time::Duration::from_millis(150));
        });
    }

    event_loop.run(move |event, event_loop_target, control_flow| {
        *control_flow = ControlFlow::Wait;

        match event {
            Event::WindowEvent { window_id, event: win_event, .. } => {
                if settings_win.as_ref().map(|(sw, _)| sw.id()) == Some(window_id) {
                    if matches!(win_event, WindowEvent::CloseRequested) {
                        settings_win = None;
                    }
                    return;
                }
                if window_id != window.id() {
                    return;
                }
                match win_event {
                    WindowEvent::CloseRequested => {
                        let elapsed = last_analytics_tick.elapsed().as_secs();
                        if elapsed > 0 {
                            let _ = add_analytics_seconds(&app_slug, &config.name, elapsed);
                        }
                        settings_win = None;
                        if config.remember_window_state {
                            persist_state(&config.name, &window, &current_theme, current_zoom);
                        }
                        #[cfg(windows)]
                        close_webview(&webview);
                        *control_flow = ControlFlow::Exit;
                    }
                    WindowEvent::Focused(true) => {
                        #[cfg(windows)]
                        {
                            set_efficiency_mode(false);
                            set_memory_level(&webview, false);
                        }
                    }
                    WindowEvent::Focused(false) => {
                        #[cfg(windows)]
                        {
                            set_memory_level(&webview, true);
                            set_efficiency_mode(true);
                            trim_rust_working_set();
                        }
                    }
                    WindowEvent::Resized(_) => {
                        let now_min = window.is_minimized();
                        if now_min != is_minimized {
                            is_minimized = now_min;
                            #[cfg(windows)]
                            {
                                set_efficiency_mode(is_minimized);
                                set_webview_suspended(&webview, is_minimized);
                                if is_minimized {
                                    trim_rust_working_set();
                                }
                            }
                        }
                    }
                    _ => {}
                }
            }
            Event::UserEvent(ue) => match ue {
                UserEvent::TitleChanged(_title) => {
                    // Keep window title strictly equal to the app name (config.name)
                }
                UserEvent::UrlChanged(url) => {
                    current_url = url;
                }
                UserEvent::AnalyticsTick => {
                    let elapsed = last_analytics_tick.elapsed().as_secs();
                    last_analytics_tick = std::time::Instant::now();
                    if elapsed > 0 {
                        let (secs_today, limit_min) = add_analytics_seconds(&app_slug, &config.name, elapsed);
                        if limit_min > 0 && secs_today >= (limit_min as u64) * 60 && !limit_overlay_shown {
                            limit_overlay_shown = true;
                            show_screen_time_overlay(&webview, &config.name, limit_min);
                        }
                    }
                }
                UserEvent::GrantBonusTime => {
                    grant_bonus_minutes(&app_slug, 15);
                    limit_overlay_shown = false;
                }
                UserEvent::CloseApp => {
                    let elapsed = last_analytics_tick.elapsed().as_secs();
                    if elapsed > 0 {
                        let _ = add_analytics_seconds(&app_slug, &config.name, elapsed);
                    }
                    settings_win = None;
                    if config.remember_window_state {
                        persist_state(&config.name, &window, &current_theme, current_zoom);
                    }
                    #[cfg(windows)]
                    close_webview(&webview);
                    *control_flow = ControlFlow::Exit;
                }
                UserEvent::Crashed => {
                    let _ = webview.load_url(&current_url);
                }
                UserEvent::SponsorBlockData { video_id, json } => {
                    let vid_json = serde_json::to_string(&video_id).unwrap_or_default();
                    let js = format!(
                        "window.__rustySponsorBlockSegments && window.__rustySponsorBlockSegments({vid_json}, {json});"
                    );
                    let _ = webview.evaluate_script(&js);
                }
                UserEvent::TogglePip => {
                    let _ = webview.evaluate_script("window.__rustyTogglePip && window.__rustyTogglePip();");
                }
                UserEvent::ToggleFullscreen => {
                    is_fullscreen = !is_fullscreen;
                    if is_fullscreen {
                        window.set_fullscreen(Some(Fullscreen::Borderless(None)));
                    } else {
                        window.set_fullscreen(None);
                    }
                }
                UserEvent::ExitFullscreen => {
                    if is_fullscreen {
                        is_fullscreen = false;
                        window.set_fullscreen(None);
                    }
                }
                UserEvent::HtmlFullscreenChanged { fullscreen } => {
                    is_fullscreen = fullscreen;
                    if fullscreen {
                        window.set_fullscreen(Some(Fullscreen::Borderless(None)));
                    } else {
                        window.set_fullscreen(None);
                    }
                }
                UserEvent::OpenSettings => {
                    persist_state(&config.name, &window, &current_theme, current_zoom);

                    // Launch standalone WinUI 3 AppSettingsWindow from Mica Frame Studio when available
                    let studio_exe = std::fs::read_to_string(rusty_base_dir().join("studio-path.txt"))
                        .ok()
                        .map(|s| PathBuf::from(s.trim()))
                        .filter(|p| p.exists())
                        .or_else(|| {
                            let fallback = PathBuf::from(r"c:\Developer\Rusty Web\v2.0\RustyStudio\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\RustyStudio.exe");
                            fallback.exists().then_some(fallback)
                        });

                    if let Some(exe) = studio_exe {
                        let _ = std::process::Command::new(exe)
                            .args(["--app-settings", &app_slug, &config.name])
                            .spawn();
                        return;
                    }

                    if let Some((ref sw, _)) = settings_win {
                        sw.set_minimized(false);
                        sw.set_focus();
                    } else {
                        let mut sb = WindowBuilder::new()
                            .with_title(format!("{} Instellingen", config.name))
                            .with_decorations(true)
                            .with_transparent(true)
                            .with_inner_size(LogicalSize::new(720.0, 500.0))
                            .with_min_inner_size(LogicalSize::new(580.0, 420.0))
                            .with_resizable(true);
                        if let Some(icon) = settings_icon.clone() {
                            sb = sb.with_window_icon(Some(icon));
                        }
                        if let Ok(sw) = sb.build(event_loop_target) {
                            #[cfg(windows)]
                            let is_light = apply_settings_mica(sw.hwnd() as isize, &current_theme);
                            #[cfg(not(windows))]
                            let is_light = current_theme == "light";
                            #[cfg(windows)]
                            let accent_hex = read_windows_accent_hex(is_light);
                            #[cfg(not(windows))]
                            let accent_hex = "#60CDFF".to_string();

                            let ipc_proxy = proxy.clone();
                            let theme_json = serde_json::to_string(&current_theme).unwrap_or_else(|_| "\"system\"".to_string());
                            let accent_json = serde_json::to_string(&accent_hex).unwrap_or_else(|_| "\"#60CDFF\"".to_string());
                            let info_json = serde_json::json!({
                                "name": config.name,
                                "author": config.author,
                                "url": config.url,
                            })
                            .to_string();
                            let init_js = format!(
                                "window.addEventListener('DOMContentLoaded', () => {{ window.__rustySettingsInit && window.__rustySettingsInit({theme_json}, {is_light}, {accent_json}, {info_json}, {current_zoom}); }});"
                            );
                            if let Ok(wv) = WebViewBuilder::with_web_context(&mut web_context)
                                .with_transparent(true)
                                .with_background_color((0, 0, 0, 0))
                                .with_html(include_str!("settings.html"))
                                .with_initialization_script(&init_js)
                                .with_ipc_handler(move |req| {
                                    if let Ok(msg) = serde_json::from_str::<SettingsIpc>(req.body()) {
                                        let _ = ipc_proxy.send_event(UserEvent::Settings(msg));
                                    }
                                })
                                .build(&sw)
                            {
                                #[cfg(windows)]
                                {
                                    set_webview_transparent_bg(&wv);
                                    apply_webview_settings(&wv, false);
                                }
                                settings_win = Some((sw, wv));
                            }
                        }
                    }
                }
                UserEvent::Settings(scmd) => match scmd {
                    SettingsIpc::CloseSettings => settings_win = None,
                    SettingsIpc::SettingsReady => {
                        if let Some((ref sw, _)) = settings_win {
                            sw.set_visible(true);
                            sw.set_focus();
                        }
                    }
                    SettingsIpc::DragSettings => {
                        if let Some((ref sw, _)) = settings_win {
                            let _ = sw.drag_window();
                        }
                    }
                    SettingsIpc::ClearBrowsingData => {
                        #[cfg(windows)]
                        clear_browsing_data(&webview);
                    }
                    SettingsIpc::SetTheme { theme } => {
                        current_theme = match theme.as_str() {
                            "dark" | "light" | "system" => theme,
                            _ => default_theme(),
                        };
                        #[cfg(windows)]
                        {
                            apply_native_caption_theme(window.hwnd() as isize, &config, &current_theme);
                            apply_preferred_color_scheme(&webview, &current_theme);
                            if let Some((ref sw, ref swv)) = settings_win {
                                let is_light = apply_settings_mica(sw.hwnd() as isize, &current_theme);
                                let accent_hex = read_windows_accent_hex(is_light);
                                let accent_json = serde_json::to_string(&accent_hex).unwrap_or_else(|_| "\"#60CDFF\"".to_string());
                                let _ = swv.evaluate_script(&format!(
                                    "window.__rustySettingsApplyTheme && window.__rustySettingsApplyTheme({is_light}, {accent_json});"
                                ));
                            }
                        }
                        persist_state(&config.name, &window, &current_theme, current_zoom);
                    }
                    SettingsIpc::SetZoom { zoom } => {
                        current_zoom = if zoom == -1.0 {
                            (current_zoom + 0.1).min(2.0)
                        } else if zoom == -2.0 {
                            (current_zoom - 0.1).max(0.5)
                        } else {
                            zoom.clamp(0.5, 2.0)
                        };
                        current_zoom = (current_zoom * 10.0).round() / 10.0;
                        let _ = webview.zoom(current_zoom);
                        if let Some((_, ref swv)) = settings_win {
                            let _ = swv.evaluate_script(&format!(
                                "window.__rustySettingsInit && window.__rustySettingsInit(null, null, {current_zoom});"
                            ));
                        }
                        persist_state(&config.name, &window, &current_theme, current_zoom);
                    }
                },
            },
            _ => {}
        }
    });
}
