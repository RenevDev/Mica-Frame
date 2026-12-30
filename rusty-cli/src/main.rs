use rusty_core::packager::{fetch_favicon_data_url, run_uninstall};
use rusty_core::{AppConfig, builtin_patches, fetch_github_patches, install_directly, save_installer};
use std::path::PathBuf;

const CURRENT_RUNTIME_VERSION: &str = "2.0.1";

fn find_sibling_exe(name: &str) -> PathBuf {
    if let Ok(exe) = std::env::current_exe() {
        if let Some(dir) = exe.parent() {
            let sibling = dir.join(name);
            if sibling.exists() {
                return sibling;
            }
        }
    }
    PathBuf::from(name)
}

fn ok_json(val: serde_json::Value) {
    println!("{}", serde_json::to_string(&val).unwrap_or_else(|_| "{}".to_string()));
}

fn err_exit(msg: &str) -> ! {
    eprintln!("{}", msg);
    std::process::exit(1);
}

fn installed_apps() -> Vec<serde_json::Value> {
    let mut items = Vec::new();
    if let Ok(local_app) = std::env::var("LOCALAPPDATA") {
        let base = PathBuf::from(local_app).join("Programs").join("RustyWeb");
        if let Ok(entries) = std::fs::read_dir(&base) {
            for entry in entries.flatten() {
                let dir = entry.path();
                let cfg_path = dir.join("app-config.json");
                if !cfg_path.exists() {
                    continue;
                }
                if let Ok(cfg) = AppConfig::load_from_file(&cfg_path) {
                    let slug = entry.file_name().to_string_lossy().to_string();
                    let exe_path = dir.join(format!("{slug}.exe"));
                    let ico_path = dir.join("app.ico");
                    items.push(serde_json::json!({
                        "slug": slug,
                        "name": cfg.name,
                        "author": cfg.author,
                        "url": cfg.url,
                        "source": cfg.source,
                        "runtime_version": cfg.runtime_version,
                        "package_hash": cfg.package_hash,
                        "update_available": cfg.runtime_version != CURRENT_RUNTIME_VERSION,
                        "exe_path": exe_path.display().to_string(),
                        "ico_path": if ico_path.exists() { Some(ico_path.display().to_string()) } else { None },
                        "config": cfg,
                    }));
                }
            }
        }
    }
    items.sort_by(|a, b| {
        a.get("name")
            .and_then(|v| v.as_str())
            .unwrap_or("")
            .to_lowercase()
            .cmp(&b.get("name").and_then(|v| v.as_str()).unwrap_or("").to_lowercase())
    });
    items
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let cmd = args.get(1).map(|s| s.as_str()).unwrap_or("");

    let runtime = find_sibling_exe("rusty-runtime.exe");
    let installer = find_sibling_exe("rusty-installer.exe");

    match cmd {
        "list-patches" => {
            ok_json(serde_json::to_value(builtin_patches()).unwrap_or_default());
        }
        "list-installed" => {
            ok_json(serde_json::Value::Array(installed_apps()));
        }
        "install" => {
            let cfg_file = args.get(2).unwrap_or_else(|| err_exit("Ontbrekend config-bestand"));
            let mut cfg = AppConfig::load_from_file(PathBuf::from(cfg_file).as_path())
                .unwrap_or_else(|e| err_exit(&e));
            cfg.runtime_version = CURRENT_RUNTIME_VERSION.to_string();
            match install_directly(&cfg, &runtime, &installer, false) {
                Ok(exe_path) => ok_json(serde_json::json!({
                    "ok": true,
                    "exe_path": exe_path.display().to_string(),
                    "message": format!("{} is geïnstalleerd op {}", cfg.name, exe_path.display()),
                })),
                Err(e) => err_exit(&e),
            }
        }
        "save-installer" => {
            let cfg_file = args.get(2).unwrap_or_else(|| err_exit("Ontbrekend config-bestand"));
            let out_file = args.get(3).unwrap_or_else(|| err_exit("Ontbrekend uitvoerbestand"));
            let mut cfg = AppConfig::load_from_file(PathBuf::from(cfg_file).as_path())
                .unwrap_or_else(|e| err_exit(&e));
            cfg.runtime_version = CURRENT_RUNTIME_VERSION.to_string();
            match save_installer(&cfg, &runtime, &installer, PathBuf::from(out_file).as_path()) {
                Ok(saved) => ok_json(serde_json::json!({
                    "ok": true,
                    "path": saved.display().to_string(),
                    "message": format!("Installer opgeslagen: {}", saved.display()),
                })),
                Err(e) => err_exit(&e),
            }
        }
        "update" => {
            let slug = args.get(2).unwrap_or_else(|| err_exit("Ontbrekende app-slug"));
            let local_app = std::env::var("LOCALAPPDATA").unwrap_or_else(|_| err_exit("LOCALAPPDATA ontbreekt"));
            let cfg_path = PathBuf::from(local_app)
                .join("Programs")
                .join("RustyWeb")
                .join(slug)
                .join("app-config.json");
            let mut cfg = AppConfig::load_from_file(&cfg_path).unwrap_or_else(|e| err_exit(&e));
            cfg.runtime_version = CURRENT_RUNTIME_VERSION.to_string();
            match install_directly(&cfg, &runtime, &installer, false) {
                Ok(exe_path) => ok_json(serde_json::json!({
                    "ok": true,
                    "exe_path": exe_path.display().to_string(),
                    "message": format!("{} is bijgewerkt.", cfg.name),
                })),
                Err(e) => err_exit(&e),
            }
        }
        "update-all" => {
            let mut updated = 0usize;
            let mut failed: Vec<String> = Vec::new();
            if let Ok(local_app) = std::env::var("LOCALAPPDATA") {
                let base = PathBuf::from(local_app).join("Programs").join("RustyWeb");
                if let Ok(entries) = std::fs::read_dir(&base) {
                    for entry in entries.flatten() {
                        let cfg_path = entry.path().join("app-config.json");
                        if !cfg_path.exists() {
                            continue;
                        }
                        match AppConfig::load_from_file(&cfg_path) {
                            Ok(mut cfg) => {
                                cfg.runtime_version = CURRENT_RUNTIME_VERSION.to_string();
                                match install_directly(&cfg, &runtime, &installer, false) {
                                    Ok(_) => updated += 1,
                                    Err(e) => failed.push(format!("{}: {}", cfg.name, e)),
                                }
                            }
                            Err(e) => failed.push(format!("{}: {}", entry.file_name().to_string_lossy(), e)),
                        }
                    }
                }
            }
            ok_json(serde_json::json!({
                "ok": failed.is_empty(),
                "updated": updated,
                "failed": failed,
                "message": if failed.is_empty() {
                    format!("{updated} app(s) bijgewerkt.")
                } else {
                    format!("{updated} bijgewerkt, {} mislukt: {}", failed.len(), failed.join(" | "))
                },
            }));
        }
        "uninstall" => {
            let slug = args.get(2).unwrap_or_else(|| err_exit("Ontbrekende app-slug"));
            match run_uninstall(slug) {
                Ok(()) => ok_json(serde_json::json!({
                    "ok": true,
                    "message": format!("{slug} is verwijderd."),
                })),
                Err(e) => err_exit(&e),
            }
        }
        "fetch-github" => {
            let repo = args.get(2).unwrap_or_else(|| err_exit("Ontbrekende repository"));
            match fetch_github_patches(repo) {
                Ok(patches) => ok_json(serde_json::to_value(patches).unwrap_or_default()),
                Err(e) => err_exit(&e),
            }
        }
        "fetch-favicon" => {
            let url = args.get(2).unwrap_or_else(|| err_exit("Ontbrekende URL"));
            ok_json(serde_json::json!({ "data_url": fetch_favicon_data_url(url) }));
        }
        _ => {
            err_exit("Gebruik: rusty-cli <list-patches|list-installed|install|save-installer|update|update-all|uninstall|fetch-github|fetch-favicon>");
        }
    }
}
