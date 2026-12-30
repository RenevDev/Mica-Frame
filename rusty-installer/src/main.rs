#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use rusty_core::AppConfig;
use rusty_core::packager::{
    InstallerPayload, decode_data_url_to_rgba, install_from_payload, read_embedded_payload,
    run_uninstall, slugify,
};
use serde::{Deserialize, Serialize};
use std::path::PathBuf;
use std::process::Command;
use tao::{
    dpi::LogicalSize,
    event::{Event, WindowEvent},
    event_loop::{ControlFlow, EventLoopBuilder},
    window::{Icon, WindowBuilder},
};
use wry::WebViewBuilder;

#[derive(Debug, Clone)]
enum UserEvent {
    Cmd(InstallerCmd),
}

#[derive(Debug, Clone, Deserialize)]
#[serde(tag = "cmd", rename_all = "snake_case")]
enum InstallerCmd {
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
    name: String,
    author: String,
    url: String,
    dest: String,
    already_installed: bool,
    uninstall_only: bool,
}

fn install_dir_for_slug(slug: &str) -> PathBuf {
    let local = std::env::var("LOCALAPPDATA").unwrap_or_else(|_| ".".to_string());
    PathBuf::from(local)
        .join("Programs")
        .join("RustyWeb")
        .join(slug)
}

fn main() {
    let args: Vec<String> = std::env::args().collect();

    // GUI Uninstall modus: Uninstall.exe --uninstall <slug>
    let uninstall_slug = if args.len() >= 3 && args[1] == "--uninstall" {
        Some(args[2].clone())
    } else {
        None
    };

    let (stub_bytes, payload_opt, slug, dest_dir, display_name, display_author, display_url) =
        if let Some(ref s) = uninstall_slug {
            let dir = install_dir_for_slug(s);
            let cfg_opt = AppConfig::load_from_file(&dir.join("app-config.json")).ok();
            let name = cfg_opt
                .as_ref()
                .map(|c| c.name.clone())
                .unwrap_or_else(|| s.clone());
            let author = cfg_opt
                .as_ref()
                .map(|c| c.author.clone())
                .unwrap_or_else(|| "Rusty Web".to_string());
            let url = cfg_opt
                .as_ref()
                .map(|c| c.url.clone())
                .unwrap_or_default();
            (Vec::new(), None, s.clone(), dir, name, author, url)
        } else {
            let exe_path = std::env::current_exe().expect("Kan eigen pad niet bepalen");
            let (stub, payload): (Vec<u8>, InstallerPayload) = read_embedded_payload(&exe_path)
                .expect("Geen geldige installer-payload gevonden in deze Setup.exe");
            let s = slugify(&payload.config.name);
            let dir = install_dir_for_slug(&s);
            let name = payload.config.name.clone();
            let author = payload.config.author.clone();
            let url = payload.config.url.clone();
            (stub, Some(payload), s, dir, name, author, url)
        };

    let uninstall_only = uninstall_slug.is_some();
    let mut installed_exe: Option<PathBuf> = None;

    let event_loop = EventLoopBuilder::<UserEvent>::with_user_event().build();
    let proxy = event_loop.create_proxy();

    let window_title = if uninstall_only {
        format!("{display_name} verwijderen")
    } else {
        format!("{display_name} Setup")
    };

    let window_icon = payload_opt
        .as_ref()
        .and_then(|p| p.config.logo_data_url.as_deref())
        .or_else(|| None)
        .and_then(decode_data_url_to_rgba)
        .and_then(|(rgba, w, h)| Icon::from_rgba(rgba, w, h).ok());

    let mut win_builder = WindowBuilder::new()
        .with_title(window_title)
        .with_decorations(false)
        .with_resizable(false)
        .with_inner_size(LogicalSize::new(520.0, 430.0));
    if let Some(icon) = window_icon {
        win_builder = win_builder.with_window_icon(Some(icon));
    }
    let window = win_builder
        .build(&event_loop)
        .expect("Kan installer-venster niet aanmaken");

    let webview = WebViewBuilder::new()
        .with_html(include_str!("installer.html"))
        .with_ipc_handler(move |req| {
            if let Ok(cmd) = serde_json::from_str::<InstallerCmd>(req.body()) {
                let _ = proxy.send_event(UserEvent::Cmd(cmd));
            }
        })
        .build(&window)
        .expect("Kan installer-webview niet aanmaken");

    event_loop.run(move |event, _, control_flow| {
        *control_flow = ControlFlow::Wait;
        match event {
            Event::WindowEvent {
                event: WindowEvent::CloseRequested,
                ..
            } => *control_flow = ControlFlow::Exit,
            Event::UserEvent(UserEvent::Cmd(cmd)) => match cmd {
                InstallerCmd::Drag => {
                    let _ = window.drag_window();
                }
                InstallerCmd::Close => {
                    *control_flow = ControlFlow::Exit;
                }
                InstallerCmd::Ready => {
                    let already_installed = dest_dir.join(format!("{slug}.exe")).exists();
                    let info = SetupInfo {
                        name: display_name.clone(),
                        author: display_author.clone(),
                        url: display_url.clone(),
                        dest: dest_dir.display().to_string(),
                        already_installed,
                        uninstall_only,
                    };
                    if let Ok(json) = serde_json::to_string(&info) {
                        let js = format!("window.__rustySetupInit && window.__rustySetupInit({json});");
                        let _ = webview.evaluate_script(&js);
                    }
                }
                InstallerCmd::Install { desktop_shortcut } => {
                    let Some(ref payload) = payload_opt else {
                        return;
                    };
                    let was_installed = dest_dir.join(format!("{slug}.exe")).exists();
                    if was_installed {
                        let mut cmd = Command::new("taskkill");
                        cmd.args(["/F", "/IM", &format!("{slug}.exe")]);
                        #[cfg(windows)]
                        {
                            use std::os::windows::process::CommandExt;
                            cmd.creation_flags(0x0800_0000);
                        }
                        let _ = cmd.output();
                        std::thread::sleep(std::time::Duration::from_millis(350));
                    }
                    let script = match install_from_payload(payload, &stub_bytes, desktop_shortcut) {
                        Ok(exe) => {
                            installed_exe = Some(exe);
                            let label = if was_installed {
                                "Update voltooid!"
                            } else {
                                "Installatie voltooid!"
                            };
                            let msg = serde_json::to_string(label).unwrap_or_default();
                            format!("window.__rustySetupDone && window.__rustySetupDone(true, {msg}, 'install');")
                        }
                        Err(e) => {
                            let msg = serde_json::to_string(&e).unwrap_or_default();
                            format!("window.__rustySetupDone && window.__rustySetupDone(false, {msg}, 'install');")
                        }
                    };
                    let _ = webview.evaluate_script(&script);
                }
                InstallerCmd::Uninstall => {
                    let script = match run_uninstall(&slug) {
                        Ok(()) => {
                            installed_exe = None;
                            let msg = serde_json::to_string("App is verwijderd.").unwrap_or_default();
                            format!("window.__rustySetupDone && window.__rustySetupDone(true, {msg}, 'uninstall');")
                        }
                        Err(e) => {
                            let msg = serde_json::to_string(&e).unwrap_or_default();
                            format!("window.__rustySetupDone && window.__rustySetupDone(false, {msg}, 'uninstall');")
                        }
                    };
                    let _ = webview.evaluate_script(&script);
                }
                InstallerCmd::Launch => {
                    if let Some(ref exe) = installed_exe {
                        let _ = Command::new(exe).spawn();
                    }
                    *control_flow = ControlFlow::Exit;
                }
            },
            _ => {}
        }
    });
}
