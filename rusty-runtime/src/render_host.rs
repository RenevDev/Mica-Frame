#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use std::path::PathBuf;
use tao::{
    dpi::LogicalSize,
    event::Event,
    event_loop::{ControlFlow, EventLoopBuilder},
    window::WindowBuilder,
};
use wry::{WebContext, WebViewBuilder};

const LOW_MEM_FLAGS: &str = "--process-per-site --enable-features=CalculateNativeWinOcclusion --disable-extensions --disable-background-networking --disable-sync --disable-default-apps --disable-component-update --disable-features=BackForwardCache,Translate,OptimizationHints,MediaRouter,InterestFeedContentSuggestions,AutofillServerCommunication,AudioServiceOutOfProcess";

#[derive(Debug, Clone, Copy)]
enum RenderEvent {
    Shutdown,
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

fn active_dir() -> PathBuf {
    let dir = rusty_base_dir().join("Active");
    let _ = std::fs::create_dir_all(&dir);
    dir
}

#[cfg(windows)]
fn is_pid_alive(pid: u32) -> bool {
    use windows::Win32::Foundation::CloseHandle;
    use windows::Win32::System::Threading::{
        GetExitCodeProcess, OpenProcess, PROCESS_QUERY_LIMITED_INFORMATION,
    };

    const STILL_ACTIVE: u32 = 259;
    unsafe {
        let Ok(handle) = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid) else {
            return false;
        };
        let mut code: u32 = 0;
        let ok = GetExitCodeProcess(handle, &mut code).is_ok();
        let _ = CloseHandle(handle);
        ok && code == STILL_ACTIVE
    }
}

#[cfg(windows)]
fn count_active_apps() -> usize {
    let dir = active_dir();
    let Ok(entries) = std::fs::read_dir(&dir) else {
        return 0;
    };
    let mut alive = 0usize;
    for entry in entries.flatten() {
        let path = entry.path();
        if path.extension().and_then(|e| e.to_str()) != Some("lock") {
            continue;
        }
        let pid_opt = path
            .file_stem()
            .and_then(|s| s.to_str())
            .and_then(|s| s.parse::<u32>().ok());
        if let Some(pid) = pid_opt {
            if is_pid_alive(pid) {
                alive += 1;
            } else {
                let _ = std::fs::remove_file(&path);
            }
        } else {
            let _ = std::fs::remove_file(&path);
        }
    }
    alive
}

#[cfg(windows)]
fn acquire_render_mutex() -> Option<isize> {
    use windows::Win32::Foundation::{ERROR_ALREADY_EXISTS, GetLastError};
    use windows::Win32::System::Threading::CreateMutexW;
    use windows::core::HSTRING;

    let name = HSTRING::from("Local\\RustyWeb_RenderHost");
    let handle = unsafe { CreateMutexW(None, true, &name) }.ok()?;
    if unsafe { GetLastError() } == ERROR_ALREADY_EXISTS {
        return None;
    }
    Some(handle.0 as isize)
}

#[cfg(windows)]
fn signal_render_ready() {
    use windows::Win32::Foundation::CloseHandle;
    use windows::Win32::System::Threading::{CreateEventW, SetEvent};
    use windows::core::HSTRING;

    let name = HSTRING::from("Local\\RustyWeb_RenderReady");
    if let Ok(evt) = unsafe { CreateEventW(None, true, false, &name) } {
        unsafe {
            let _ = SetEvent(evt);
            let _ = CloseHandle(evt);
        }
    }
}

#[cfg(windows)]
fn set_low_mem_and_suspend(webview: &wry::WebView) {
    use webview2_com::Microsoft::Web::WebView2::Win32::{
        COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_LOW, ICoreWebView2_19, ICoreWebView2_3,
    };
    use windows::core::Interface;
    use wry::WebViewExtWindows;

    let controller = webview.controller();
    if let Ok(core) = unsafe { controller.CoreWebView2() } {
        if let Ok(c19) = core.cast::<ICoreWebView2_19>() {
            let _ = unsafe { c19.SetMemoryUsageTargetLevel(COREWEBVIEW2_MEMORY_USAGE_TARGET_LEVEL_LOW) };
        }
        if let Ok(c3) = core.cast::<ICoreWebView2_3>() {
            let _ = unsafe { c3.TrySuspend(None) };
        }
    }
}

#[cfg(windows)]
fn trim_working_set() {
    use windows::Win32::System::Threading::{GetCurrentProcess, SetProcessWorkingSetSize};
    unsafe {
        let _ = SetProcessWorkingSetSize(GetCurrentProcess(), usize::MAX, usize::MAX);
    }
}

#[cfg(windows)]
fn enable_efficiency_mode() {
    use windows::Win32::System::Threading::{
        GetCurrentProcess, PROCESS_POWER_THROTTLING_CURRENT_VERSION,
        PROCESS_POWER_THROTTLING_EXECUTION_SPEED, PROCESS_POWER_THROTTLING_STATE,
        ProcessPowerThrottling, SetProcessInformation,
    };
    let state = PROCESS_POWER_THROTTLING_STATE {
        Version: PROCESS_POWER_THROTTLING_CURRENT_VERSION,
        ControlMask: PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
        StateMask: PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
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

fn main() {
    if std::env::var("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS").is_err() {
        std::env::set_var("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", LOW_MEM_FLAGS);
    }

    #[cfg(windows)]
    let _mutex_guard = match acquire_render_mutex() {
        Some(h) => h,
        None => return,
    };

    let event_loop = EventLoopBuilder::<RenderEvent>::with_user_event().build();
    let proxy = event_loop.create_proxy();

    let window = WindowBuilder::new()
        .with_title("Rusty Web Render")
        .with_visible(false)
        .with_decorations(false)
        .with_inner_size(LogicalSize::new(1.0, 1.0))
        .build(&event_loop)
        .expect("Kan Rusty Web Render host niet aanmaken");

    let mut web_context = WebContext::new(Some(shared_engine_dir()));
    let _webview = WebViewBuilder::with_web_context(&mut web_context)
        .with_url("about:blank")
        .build(&window)
        .expect("Kan gedeelde WebView2 engine niet starten");

    #[cfg(windows)]
    {
        set_low_mem_and_suspend(&_webview);
        enable_efficiency_mode();
        trim_working_set();
        signal_render_ready();
    }

    // Watchdog: sluit automatisch zodra alle Rusty Web Apps dicht zijn
    std::thread::spawn(move || {
        let mut zero_streak = 0u32;
        loop {
            std::thread::sleep(std::time::Duration::from_secs(3));
            #[cfg(windows)]
            {
                if count_active_apps() == 0 {
                    zero_streak += 1;
                    if zero_streak >= 2 {
                        let _ = proxy.send_event(RenderEvent::Shutdown);
                        break;
                    }
                } else {
                    zero_streak = 0;
                }
            }
        }
    });

    event_loop.run(move |event, _, control_flow| {
        *control_flow = ControlFlow::Wait;
        if let Event::UserEvent(RenderEvent::Shutdown) = event {
            *control_flow = ControlFlow::Exit;
        }
    });
}
