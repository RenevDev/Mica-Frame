#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use rusty_core::packager::embed_ico_into_exe;
use serde::{Deserialize, Serialize};
use std::fs::{self, File};
use std::io::{Read, Seek, SeekFrom, Write};
use std::path::{Path, PathBuf};
use std::process::Command;
use tao::{
    dpi::LogicalSize,
    event::{Event, WindowEvent},
    event_loop::{ControlFlow, EventLoopBuilder},
    window::{Icon, WindowBuilder},
};
use wry::WebViewBuilder;

const MAGIC: &[u8; 8] = b"MICAFSET";
const APP_VERSION: &str = "2.0.3-dev.3";
const APP_NAME: &str = "Mica Frame";
const UNINSTALL_KEY: &str = r"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\MicaFrame";

#[cfg(windows)]
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

#[derive(Debug, Clone)]
enum UserEvent {
    Cmd(SetupCmd),
    Progress(String),
    Done {
        ok: bool,
        msg: String,
        mode: &'static str,
        launched_exe: Option<PathBuf>,
    },
}

#[derive(Debug, Clone, Deserialize)]
#[serde(tag = "cmd", rename_all = "snake_case")]
enum SetupCmd {
    Ready,
    Drag,
    Close,
    Install {
        #[serde(default)]
        desktop_shortcut: bool,
    },
    Uninstall,
    Launch,
}

#[derive(Debug, Clone, Serialize)]
struct SetupInfo {
    version: String,
    dest: String,
    already_installed: bool,
    uninstall_only: bool,
}

fn hidden_cmd(program: &str) -> Command {
    let mut cmd = Command::new(program);
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        cmd.creation_flags(CREATE_NO_WINDOW);
    }
    cmd
}

fn install_dir() -> PathBuf {
    let local = std::env::var("LOCALAPPDATA").unwrap_or_else(|_| ".".to_string());
    PathBuf::from(local).join("Programs").join("MicaFrame")
}

fn rusty_state_dir() -> PathBuf {
    let local = std::env::var("LOCALAPPDATA").unwrap_or_else(|_| ".".to_string());
    PathBuf::from(local).join("RustyWeb")
}

fn start_menu_lnk() -> PathBuf {
    let appdata = std::env::var("APPDATA").unwrap_or_else(|_| ".".to_string());
    PathBuf::from(appdata)
        .join("Microsoft")
        .join("Windows")
        .join("Start Menu")
        .join("Programs")
        .join("Mica Frame.lnk")
}

fn desktop_lnk() -> PathBuf {
    let user = std::env::var("USERPROFILE").unwrap_or_else(|_| ".".to_string());
    PathBuf::from(user).join("Desktop").join("Mica Frame.lnk")
}

fn pack_mode(zip_path: &Path, out_exe: &Path, ico_path: Option<&Path>) -> Result<(), String> {
    let self_exe = std::env::current_exe().map_err(|e| format!("current_exe: {e}"))?;
    if let Some(parent) = out_exe.parent() {
        fs::create_dir_all(parent).map_err(|e| format!("create_dir_all: {e}"))?;
    }
    fs::copy(&self_exe, out_exe).map_err(|e| format!("copy stub: {e}"))?;

    if let Some(ico) = ico_path {
        if ico.exists() {
            let ico_bytes = fs::read(ico).map_err(|e| format!("read ico: {e}"))?;
            embed_ico_into_exe(out_exe, &ico_bytes)?;
        }
    }

    let zip_len = fs::metadata(zip_path)
        .map_err(|e| format!("zip metadata: {e}"))?
        .len();
    let mut out = fs::OpenOptions::new()
        .append(true)
        .open(out_exe)
        .map_err(|e| format!("open out_exe: {e}"))?;
    let mut zf = File::open(zip_path).map_err(|e| format!("open zip: {e}"))?;
    std::io::copy(&mut zf, &mut out).map_err(|e| format!("append zip: {e}"))?;
    out.write_all(&zip_len.to_le_bytes())
        .map_err(|e| format!("write zip len: {e}"))?;
    out.write_all(MAGIC)
        .map_err(|e| format!("write magic: {e}"))?;
    Ok(())
}

/// Returns `(stub_len, zip_len)` if the exe has an appended `MICAFSET` payload.
fn detect_payload(exe_path: &Path) -> Option<(u64, u64)> {
    let mut f = File::open(exe_path).ok()?;
    let total = f.metadata().ok()?.len();
    if total < 16 {
        return None;
    }
    f.seek(SeekFrom::End(-16)).ok()?;
    let mut footer = [0u8; 16];
    f.read_exact(&mut footer).ok()?;
    if &footer[8..16] != MAGIC {
        return None;
    }
    let zip_len = u64::from_le_bytes(footer[0..8].try_into().ok()?);
    if zip_len == 0 || zip_len + 16 > total {
        return None;
    }
    Some((total - 16 - zip_len, zip_len))
}

fn load_window_icon(ico_path: &Path) -> Option<Icon> {
    let bytes = fs::read(ico_path).ok()?;
    let icon_dir = ico::IconDir::read(std::io::Cursor::new(bytes)).ok()?;
    let entry = icon_dir
        .entries()
        .iter()
        .max_by_key(|e| e.width())?;
    let img = entry.decode().ok()?;
    let rgba = img.rgba_data().to_vec();
    Icon::from_rgba(rgba, img.width(), img.height()).ok()
}

fn escape_ps(s: &str) -> String {
    s.replace('\'', "''")
}

fn create_shortcut(lnk: &Path, target: &Path, work_dir: &Path, icon_path: &Path) -> Result<(), String> {
    if let Some(parent) = lnk.parent() {
        fs::create_dir_all(parent).map_err(|e| format!("shortcut dir: {e}"))?;
    }
    let script = format!(
        "$ws = New-Object -ComObject WScript.Shell; \
         $s = $ws.CreateShortcut('{}'); \
         $s.TargetPath = '{}'; \
         $s.WorkingDirectory = '{}'; \
         $s.IconLocation = '{}'; \
         $s.Description = 'Mica Frame Studio'; \
         $s.Save()",
        escape_ps(&lnk.display().to_string()),
        escape_ps(&target.display().to_string()),
        escape_ps(&work_dir.display().to_string()),
        escape_ps(&icon_path.display().to_string()),
    );
    let out = hidden_cmd("powershell.exe")
        .args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", &script])
        .output()
        .map_err(|e| format!("powershell shortcut: {e}"))?;
    if !out.status.success() {
        return Err(format!(
            "Snelkoppeling maken mislukt: {}",
            String::from_utf8_lossy(&out.stderr)
        ));
    }
    Ok(())
}

fn register_uninstall(dest: &Path, studio_exe: &Path, ico_path: &Path, uninst_exe: &Path) {
    let icon_val = if ico_path.exists() {
        ico_path.display().to_string()
    } else {
        studio_exe.display().to_string()
    };
    let entries = [
        ("DisplayName", APP_NAME.to_string()),
        ("DisplayVersion", APP_VERSION.to_string()),
        ("Publisher", "Mica Frame".to_string()),
        ("DisplayIcon", icon_val),
        ("InstallLocation", dest.display().to_string()),
        ("UninstallString", format!("\"{}\" --uninstall", uninst_exe.display())),
    ];
    for (name, val) in entries {
        let _ = hidden_cmd("reg")
            .args(["add", UNINSTALL_KEY, "/v", name, "/t", "REG_SZ", "/d", &val, "/f"])
            .output();
    }
    let _ = hidden_cmd("reg")
        .args(["add", UNINSTALL_KEY, "/v", "NoModify", "/t", "REG_DWORD", "/d", "1", "/f"])
        .output();
    let _ = hidden_cmd("reg")
        .args(["add", UNINSTALL_KEY, "/v", "NoRepair", "/t", "REG_DWORD", "/d", "1", "/f"])
        .output();
}

fn run_install(
    desktop_shortcut: bool,
    proxy: &tao::event_loop::EventLoopProxy<UserEvent>,
) -> Result<PathBuf, String> {
    let self_exe = std::env::current_exe().map_err(|e| format!("current_exe: {e}"))?;
    let (stub_len, zip_len) = detect_payload(&self_exe)
        .ok_or_else(|| "Geen installatiepakket gevonden in deze setup.".to_string())?;
    let dest = install_dir();
    let studio_exe = dest.join("RustyStudio.exe");
    let ico_path = dest.join("Assets").join("mica-frame.ico");
    let uninst_exe = dest.join("Uninstall-MicaFrame.exe");

    let _ = proxy.send_event(UserEvent::Progress("Actieve vensters sluiten…".into()));
    let _ = hidden_cmd("taskkill").args(["/F", "/IM", "RustyStudio.exe"]).output();
    std::thread::sleep(std::time::Duration::from_millis(300));

    let _ = proxy.send_event(UserEvent::Progress("Bestanden uitpakken…".into()));
    fs::create_dir_all(&dest).map_err(|e| format!("Doelmap maken mislukt: {e}"))?;

    let tmp_zip = std::env::temp_dir().join(format!("micaframe_setup_{}.zip", std::process::id()));
    {
        let mut src = File::open(&self_exe).map_err(|e| format!("open setup: {e}"))?;
        src.seek(SeekFrom::Start(stub_len)).map_err(|e| format!("seek zip: {e}"))?;
        let mut dst = File::create(&tmp_zip).map_err(|e| format!("create tmp zip: {e}"))?;
        let mut limited = src.take(zip_len);
        std::io::copy(&mut limited, &mut dst).map_err(|e| format!("copy zip: {e}"))?;
    }

    let tar_exe = if Path::new(r"C:\Windows\System32\tar.exe").exists() {
        r"C:\Windows\System32\tar.exe"
    } else {
        "tar.exe"
    };
    let tar_out = hidden_cmd(tar_exe)
        .args([
            "-xf",
            &tmp_zip.display().to_string(),
            "-C",
            &dest.display().to_string(),
        ])
        .output()
        .map_err(|e| format!("tar uitvoeren mislukt: {e}"))?;
    let _ = fs::remove_file(&tmp_zip);
    if !tar_out.status.success() {
        return Err(format!(
            "Uitpakken mislukt: {}",
            String::from_utf8_lossy(&tar_out.stderr)
        ));
    }

    // Write clean uninstaller stub (without payload)
    {
        let src = File::open(&self_exe).map_err(|e| format!("open stub: {e}"))?;
        let mut dst = File::create(&uninst_exe).map_err(|e| format!("create uninst: {e}"))?;
        let mut limited = src.take(stub_len);
        std::io::copy(&mut limited, &mut dst).map_err(|e| format!("copy stub: {e}"))?;
    }

    // Save Studio path so installed web apps open Settings in Studio
    let state_dir = rusty_state_dir();
    let _ = fs::create_dir_all(&state_dir);
    let _ = fs::write(state_dir.join("studio-path.txt"), studio_exe.display().to_string());

    let _ = proxy.send_event(UserEvent::Progress("Snelkoppelingen aanmaken…".into()));
    let icon_for_lnk = if ico_path.exists() { &ico_path } else { &studio_exe };
    let _ = create_shortcut(&start_menu_lnk(), &studio_exe, &dest, icon_for_lnk);
    if desktop_shortcut {
        let _ = create_shortcut(&desktop_lnk(), &studio_exe, &dest, icon_for_lnk);
    }

    let _ = proxy.send_event(UserEvent::Progress("Registreren in Windows…".into()));
    register_uninstall(&dest, &studio_exe, &ico_path, &uninst_exe);

    Ok(studio_exe)
}

fn run_uninstall() -> Result<(), String> {
    let dest = install_dir();
    let _ = hidden_cmd("taskkill").args(["/F", "/IM", "RustyStudio.exe"]).output();
    std::thread::sleep(std::time::Duration::from_millis(250));

    let _ = fs::remove_file(start_menu_lnk());
    let _ = fs::remove_file(desktop_lnk());
    let _ = hidden_cmd("reg").args(["delete", UNINSTALL_KEY, "/f"]).output();

    // Remove studio-path.txt if it pointed here
    let sp = rusty_state_dir().join("studio-path.txt");
    if let Ok(text) = fs::read_to_string(&sp) {
        if text.to_lowercase().contains("micaframe") {
            let _ = fs::remove_file(sp);
        }
    }

    // Schedule delayed directory cleanup (so the running uninstaller exe can delete itself)
    let cmd_str = format!(
        "ping 127.0.0.1 -n 2 > nul & rmdir /s /q \"{}\"",
        dest.display()
    );
    let _ = hidden_cmd("cmd.exe").args(["/C", &cmd_str]).spawn();
    Ok(())
}

fn main() {
    let args: Vec<String> = std::env::args().collect();

    // Headless packager mode: mica-setup.exe --pack <zip_path> <out_exe> [ico_path]
    if args.len() >= 4 && args[1] == "--pack" {
        let zip_path = Path::new(&args[2]);
        let out_exe = Path::new(&args[3]);
        let ico_path = args.get(4).map(Path::new);
        match pack_mode(zip_path, out_exe, ico_path) {
            Ok(()) => {
                println!("Packed installer: {}", out_exe.display());
                return;
            }
            Err(e) => {
                eprintln!("Pack error: {e}");
                std::process::exit(1);
            }
        }
    }

    let uninstall_only = args.iter().any(|a| a == "--uninstall");
    let dest = install_dir();
    let ico_candidate = dest.join("Assets").join("mica-frame.ico");
    let win_icon = load_window_icon(&ico_candidate);

    let event_loop = EventLoopBuilder::<UserEvent>::with_user_event().build();
    let proxy = event_loop.create_proxy();

    let mut wb = WindowBuilder::new()
        .with_title("Mica Frame Setup")
        .with_inner_size(LogicalSize::new(460.0, 340.0))
        .with_resizable(false)
        .with_decorations(false)
        .with_transparent(false);
    if let Some(icon) = win_icon {
        wb = wb.with_window_icon(Some(icon));
    }
    let window = wb.build(&event_loop).expect("Kan setup-venster niet maken");

    // Center window on primary monitor
    if let Some(monitor) = window.current_monitor().or_else(|| window.primary_monitor()) {
        let ms = monitor.size();
        let ws = window.outer_size();
        let x = monitor.position().x + ((ms.width as i32 - ws.width as i32) / 2);
        let y = monitor.position().y + ((ms.height as i32 - ws.height as i32) / 2);
        window.set_outer_position(tao::dpi::PhysicalPosition::new(x, y));
    }

    let html = include_str!("setup.html");
    let ipc_proxy = proxy.clone();
    let webview = WebViewBuilder::new()
        .with_html(html)
        .with_ipc_handler(move |req| {
            if let Ok(cmd) = serde_json::from_str::<SetupCmd>(req.body()) {
                let _ = ipc_proxy.send_event(UserEvent::Cmd(cmd));
            }
        })
        .build(&window)
        .expect("Kan WebView2 niet initialiseren");

    let mut installed_exe: Option<PathBuf> = None;

    event_loop.run(move |event, _, control_flow| {
        *control_flow = ControlFlow::Wait;
        match event {
            Event::WindowEvent {
                event: WindowEvent::CloseRequested,
                ..
            } => *control_flow = ControlFlow::Exit,
            Event::UserEvent(UserEvent::Progress(text)) => {
                if let Ok(json) = serde_json::to_string(&text) {
                    let _ = webview.evaluate_script(&format!(
                        "window.__micaSetupProgress && window.__micaSetupProgress({json});"
                    ));
                }
            }
            Event::UserEvent(UserEvent::Done {
                ok,
                msg,
                mode,
                launched_exe,
            }) => {
                installed_exe = launched_exe;
                let msg_json = serde_json::to_string(&msg).unwrap_or_else(|_| "\"\"".into());
                let _ = webview.evaluate_script(&format!(
                    "window.__micaSetupDone && window.__micaSetupDone({ok}, {msg_json}, '{mode}');"
                ));
            }
            Event::UserEvent(UserEvent::Cmd(cmd)) => match cmd {
                SetupCmd::Drag => {
                    let _ = window.drag_window();
                }
                SetupCmd::Close => {
                    *control_flow = ControlFlow::Exit;
                }
                SetupCmd::Ready => {
                    let info = SetupInfo {
                        version: APP_VERSION.to_string(),
                        dest: dest.display().to_string(),
                        already_installed: dest.join("RustyStudio.exe").exists(),
                        uninstall_only,
                    };
                    if let Ok(json) = serde_json::to_string(&info) {
                        let _ = webview.evaluate_script(&format!(
                            "window.__micaSetupInit && window.__micaSetupInit({json});"
                        ));
                    }
                }
                SetupCmd::Install { desktop_shortcut } => {
                    let bg_proxy = proxy.clone();
                    std::thread::spawn(move || {
                        let res = run_install(desktop_shortcut, &bg_proxy);
                        match res {
                            Ok(exe) => {
                                let _ = bg_proxy.send_event(UserEvent::Done {
                                    ok: true,
                                    msg: "Mica Frame is succesvol geïnstalleerd.".into(),
                                    mode: "install",
                                    launched_exe: Some(exe),
                                });
                            }
                            Err(e) => {
                                let _ = bg_proxy.send_event(UserEvent::Done {
                                    ok: false,
                                    msg: e,
                                    mode: "install",
                                    launched_exe: None,
                                });
                            }
                        }
                    });
                }
                SetupCmd::Uninstall => {
                    let bg_proxy = proxy.clone();
                    std::thread::spawn(move || {
                        match run_uninstall() {
                            Ok(()) => {
                                let _ = bg_proxy.send_event(UserEvent::Done {
                                    ok: true,
                                    msg: "Mica Frame is verwijderd.".into(),
                                    mode: "uninstall",
                                    launched_exe: None,
                                });
                            }
                            Err(e) => {
                                let _ = bg_proxy.send_event(UserEvent::Done {
                                    ok: false,
                                    msg: e,
                                    mode: "uninstall",
                                    launched_exe: None,
                                });
                            }
                        }
                    });
                }
                SetupCmd::Launch => {
                    if let Some(ref exe) = installed_exe {
                        let _ = Command::new("explorer.exe").arg(exe).spawn();
                    }
                    *control_flow = ControlFlow::Exit;
                }
            },
            _ => {}
        }
    });
}
