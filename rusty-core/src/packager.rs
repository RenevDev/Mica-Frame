use crate::config::AppConfig;
use base64::{Engine as _, engine::general_purpose::STANDARD as BASE64};
use image::ImageReader;
use serde::{Deserialize, Serialize};
use std::fs;
use std::io::{Cursor, Read};
use std::path::{Path, PathBuf};
use std::process::Command;

pub const INSTALLER_MAGIC: &[u8; 10] = b"RUSTYINST1";

#[cfg(windows)]
fn hidden_cmd(program: &str) -> Command {
    use std::os::windows::process::CommandExt;
    const CREATE_NO_WINDOW: u32 = 0x0800_0000;
    let mut cmd = Command::new(program);
    cmd.creation_flags(CREATE_NO_WINDOW);
    cmd
}

#[cfg(not(windows))]
fn hidden_cmd(program: &str) -> Command {
    Command::new(program)
}

/// Decodeert een base64 data-URL naar 64x64 RGBA pixels voor een native Windows venstericoon.
pub fn decode_data_url_to_rgba(data_url: &str) -> Option<(Vec<u8>, u32, u32)> {
    let b64 = data_url
        .split_once(',')
        .map(|(_, rest)| rest)
        .unwrap_or(data_url);
    let bytes = BASE64.decode(b64.trim()).ok()?;
    let img = ImageReader::new(Cursor::new(bytes))
        .with_guessed_format()
        .ok()?
        .decode()
        .ok()?;
    let resized = img.resize_exact(64, 64, image::imageops::FilterType::Lanczos3);
    let rgba = resized.to_rgba8();
    Some((rgba.into_raw(), 64, 64))
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct InstallerPayload {
    pub config: AppConfig,
    pub runtime_bytes_b64: String,
    pub ico_bytes_b64: Option<String>,
}

/// Haalt de hostnaam uit een URL (zonder protocol of pad).
fn extract_host(site_url: &str) -> Option<String> {
    let without_scheme = site_url
        .trim()
        .strip_prefix("https://")
        .or_else(|| site_url.trim().strip_prefix("http://"))
        .unwrap_or(site_url.trim());
    let host_port = without_scheme.split('/').next()?.split('?').next()?.split('#').next()?;
    let host = host_port.split(':').next()?.trim();
    if host.is_empty() {
        None
    } else {
        Some(host.to_string())
    }
}

/// Haalt automatisch de favicon van een website op als base64 data-URL (PNG).
pub fn fetch_favicon_data_url(site_url: &str) -> Option<String> {
    let host = extract_host(site_url)?;
    let favicon_url = format!("https://www.google.com/s2/favicons?domain={host}&sz=128");
    let resp = ureq::get(&favicon_url)
        .set("User-Agent", "RustyWeb/1.0")
        .call()
        .ok()?;
    let mut bytes = Vec::new();
    resp.into_reader().take(2 * 1024 * 1024).read_to_end(&mut bytes).ok()?;
    if bytes.is_empty() {
        return None;
    }
    let encoded = BASE64.encode(&bytes);
    Some(format!("data:image/png;base64,{encoded}"))
}

/// Maakt een veilige map-/bestandsnaam van een app-naam.
pub fn slugify(name: &str) -> String {
    let mut out = String::new();
    for ch in name.chars() {
        if ch.is_ascii_alphanumeric() {
            out.push(ch);
        } else if (ch == ' ' || ch == '-' || ch == '_') && !out.ends_with('-') && !out.is_empty() {
            out.push('-');
        }
    }
    let trimmed = out.trim_matches('-').to_string();
    if trimmed.is_empty() {
        "RustyApp".to_string()
    } else {
        trimmed
    }
}

/// Converteert een data-URL (PNG/JPG/WebP) naar `.ico` bytes.
pub fn convert_data_url_to_ico_bytes(data_url: &str) -> Result<Vec<u8>, String> {
    let b64 = data_url
        .split_once(',')
        .map(|(_, rest)| rest)
        .unwrap_or(data_url);
    let bytes = BASE64
        .decode(b64.trim())
        .map_err(|e| format!("Ongeldige logo-afbeelding (base64): {e}"))?;

    let img = ImageReader::new(Cursor::new(bytes))
        .with_guessed_format()
        .map_err(|e| format!("Kon logo-formaat niet herkennen: {e}"))?
        .decode()
        .map_err(|e| format!("Kon logo niet decoderen: {e}"))?;

    let mut icon_dir = ico::IconDir::new(ico::ResourceType::Icon);
    for size in [256u32, 64, 48, 32, 16] {
        let resized = img.resize_exact(size, size, image::imageops::FilterType::Lanczos3);
        let rgba = resized.to_rgba8();
        let icon_image = ico::IconImage::from_rgba_data(size, size, rgba.into_raw());
        let entry = ico::IconDirEntry::encode(&icon_image)
            .map_err(|e| format!("ICO-encoding mislukt voor {size}x{size}: {e}"))?;
        icon_dir.add_entry(entry);
    }

    let mut out = Vec::new();
    icon_dir
        .write(&mut out)
        .map_err(|e| format!("Kan .ico niet schrijven: {e}"))?;
    Ok(out)
}

/// Converteert een data-URL (PNG/JPG/WebP) naar een `.ico` bestand op schijf.
pub fn convert_data_url_to_ico(data_url: &str, out_ico: &Path) -> Result<(), String> {
    let bytes = convert_data_url_to_ico_bytes(data_url)?;
    fs::write(out_ico, bytes).map_err(|e| format!("Kan .ico bestand niet aanmaken: {e}"))
}

fn prepare_config_and_ico(config: &AppConfig) -> (AppConfig, Option<Vec<u8>>) {
    let mut saved_config = config.clone();
    if saved_config.logo_data_url.as_deref().unwrap_or("").trim().is_empty() {
        if let Some(fav) = fetch_favicon_data_url(&saved_config.url) {
            saved_config.logo_data_url = Some(fav);
        }
    }
    let ico_bytes = saved_config
        .logo_data_url
        .as_deref()
        .and_then(|d| convert_data_url_to_ico_bytes(d).ok());
    if ico_bytes.is_some() {
        saved_config.logo_file = Some("app.ico".to_string());
    }
    (saved_config, ico_bytes)
}

#[cfg(windows)]
fn create_shortcut_native(
    lnk_path: &Path,
    target_path: &Path,
    working_dir: &Path,
    icon_path: Option<&Path>,
) {
    use windows::Win32::System::Com::{
        CLSCTX_INPROC_SERVER, COINIT_APARTMENTTHREADED, CoCreateInstance, CoInitializeEx,
        CoUninitialize, IPersistFile,
    };
    use windows::Win32::UI::Shell::{IShellLinkW, ShellLink};
    use windows::core::{HSTRING, Interface};

    unsafe {
        let hr = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        let should_uninit = hr.is_ok();

        if let Ok(link) = CoCreateInstance::<_, IShellLinkW>(&ShellLink, None, CLSCTX_INPROC_SERVER)
        {
            let _ = link.SetPath(&HSTRING::from(target_path.to_string_lossy().as_ref()));
            let _ = link.SetWorkingDirectory(&HSTRING::from(working_dir.to_string_lossy().as_ref()));
            if let Some(ico) = icon_path {
                if ico.exists() {
                    let _ = link.SetIconLocation(&HSTRING::from(ico.to_string_lossy().as_ref()), 0);
                }
            }
            if let Ok(persist) = link.cast::<IPersistFile>() {
                let _ = persist.Save(&HSTRING::from(lnk_path.to_string_lossy().as_ref()), true);
            }
        }

        if should_uninit {
            CoUninitialize();
        }
    }
}

#[cfg(windows)]
fn write_uninstall_registry_native(
    slug: &str,
    display_name: &str,
    publisher: &str,
    install_location: &str,
    uninstall_cmd: &str,
    display_icon: Option<&str>,
) {
    use windows::Win32::System::Registry::{
        HKEY, HKEY_CURRENT_USER, KEY_WRITE, REG_DWORD, REG_SZ, RegCloseKey, RegCreateKeyExW,
        RegSetValueExW,
    };
    use windows::core::HSTRING;

    let subkey = format!("Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\RustyWeb_{slug}");
    let subkey_h = HSTRING::from(subkey);
    let mut hkey = HKEY::default();

    unsafe {
        if RegCreateKeyExW(
            HKEY_CURRENT_USER,
            &subkey_h,
            0,
            None,
            windows::Win32::System::Registry::REG_OPTION_NON_VOLATILE,
            KEY_WRITE,
            None,
            &mut hkey,
            None,
        )
        .is_err()
        {
            return;
        }

        let set_sz = |name: &str, val: &str| {
            let name_h = HSTRING::from(name);
            let mut wide: Vec<u16> = val.encode_utf16().chain(std::iter::once(0)).collect();
            let bytes = std::slice::from_raw_parts(wide.as_mut_ptr() as *const u8, wide.len() * 2);
            let _ = RegSetValueExW(hkey, &name_h, 0, REG_SZ, Some(bytes));
        };

        let set_dword = |name: &str, val: u32| {
            let name_h = HSTRING::from(name);
            let bytes = val.to_le_bytes();
            let _ = RegSetValueExW(hkey, &name_h, 0, REG_DWORD, Some(&bytes));
        };

        set_sz("DisplayName", display_name);
        set_sz("Publisher", publisher);
        set_sz("DisplayVersion", "1.0.0");
        set_sz("InstallLocation", install_location);
        set_sz("UninstallString", uninstall_cmd);
        set_dword("NoModify", 1);
        set_dword("NoRepair", 1);
        if let Some(ico) = display_icon {
            set_sz("DisplayIcon", ico);
        }

        let _ = RegCloseKey(hkey);
    }
}

#[cfg(windows)]
fn delete_uninstall_registry_native(slug: &str) {
    use windows::Win32::System::Registry::{HKEY_CURRENT_USER, RegDeleteTreeW};
    use windows::core::HSTRING;

    let subkey = format!("Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\RustyWeb_{slug}");
    let subkey_h = HSTRING::from(subkey);
    unsafe {
        let _ = RegDeleteTreeW(HKEY_CURRENT_USER, &subkey_h);
    }
}

/// Bakt een `.ico` bestand direct in de Windows executable resources (`RT_ICON` + `RT_GROUP_ICON`)
/// zodat `<AppSlug>.exe` zelf het app-icoon toont in Verkenner en op de taakbalk.
#[cfg(windows)]
pub fn embed_ico_into_exe(exe_path: &Path, ico_bytes: &[u8]) -> Result<(), String> {
    use windows::Win32::System::LibraryLoader::{
        BeginUpdateResourceW, EndUpdateResourceW, UpdateResourceW,
    };
    use windows::core::{HSTRING, PCWSTR};

    if ico_bytes.len() < 6 {
        return Err("Ongeldige ICO-data".to_string());
    }
    let count = u16::from_le_bytes([ico_bytes[4], ico_bytes[5]]) as usize;
    if ico_bytes.len() < 6 + count * 16 {
        return Err("Onvolledige ICO-header".to_string());
    }

    let exe_h = HSTRING::from(exe_path.to_string_lossy().as_ref());
    let handle = unsafe { BeginUpdateResourceW(&exe_h, false) }
        .map_err(|e| format!("BeginUpdateResourceW mislukt: {e}"))?;

    // RT_ICON = 3, RT_GROUP_ICON = 14
    let rt_icon = PCWSTR(3usize as *const u16);
    let rt_group_icon = PCWSTR(14usize as *const u16);
    let lang_neutral: u16 = 0;

    // GRPICONDIR header (6 bytes) + entries (14 bytes each)
    let mut grp = Vec::with_capacity(6 + count * 14);
    grp.extend_from_slice(&ico_bytes[0..6]);

    for i in 0..count {
        let off = 6 + i * 16;
        let width = ico_bytes[off];
        let height = ico_bytes[off + 1];
        let color_count = ico_bytes[off + 2];
        let reserved = ico_bytes[off + 3];
        let planes = u16::from_le_bytes([ico_bytes[off + 4], ico_bytes[off + 5]]);
        let bit_count = u16::from_le_bytes([ico_bytes[off + 6], ico_bytes[off + 7]]);
        let bytes_in_res = u32::from_le_bytes([
            ico_bytes[off + 8],
            ico_bytes[off + 9],
            ico_bytes[off + 10],
            ico_bytes[off + 11],
        ]) as usize;
        let img_offset = u32::from_le_bytes([
            ico_bytes[off + 12],
            ico_bytes[off + 13],
            ico_bytes[off + 14],
            ico_bytes[off + 15],
        ]) as usize;

        if img_offset + bytes_in_res > ico_bytes.len() {
            continue;
        }
        let icon_id = (i + 1) as u16;
        let img_slice = &ico_bytes[img_offset..img_offset + bytes_in_res];
        let res_name = PCWSTR(icon_id as usize as *const u16);
        let _ = unsafe {
            UpdateResourceW(
                handle,
                rt_icon,
                res_name,
                lang_neutral,
                Some(img_slice.as_ptr() as *const _),
                img_slice.len() as u32,
            )
        };

        grp.push(width);
        grp.push(height);
        grp.push(color_count);
        grp.push(reserved);
        grp.extend_from_slice(&planes.to_le_bytes());
        grp.extend_from_slice(&bit_count.to_le_bytes());
        grp.extend_from_slice(&(bytes_in_res as u32).to_le_bytes());
        grp.extend_from_slice(&icon_id.to_le_bytes());
    }

    let group_name = PCWSTR(1usize as *const u16);
    let _ = unsafe {
        UpdateResourceW(
            handle,
            rt_group_icon,
            group_name,
            lang_neutral,
            Some(grp.as_ptr() as *const _),
            grp.len() as u32,
        )
    };

    unsafe { EndUpdateResourceW(handle, false) }
        .map_err(|e| format!("EndUpdateResourceW mislukt: {e}"))?;
    Ok(())
}

#[cfg(not(windows))]
pub fn embed_ico_into_exe(_exe_path: &Path, _ico_bytes: &[u8]) -> Result<(), String> {
    Ok(())
}

fn register_windows_app(
    config: &AppConfig,
    slug: &str,
    install_dir: &Path,
    exe_path: &Path,
    ico_path: &Path,
    uninstall_exe: &Path,
    create_desktop_shortcut: bool,
) {
    // Startmenu snelkoppeling direct in Programs\ zodat hij onder de eigen letter staat
    let local_app_data = std::env::var("LOCALAPPDATA").unwrap_or_else(|_| ".".to_string());
    let start_menu = std::env::var("APPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(|_| PathBuf::from(&local_app_data))
        .join("Microsoft")
        .join("Windows")
        .join("Start Menu")
        .join("Programs");
    let _ = fs::create_dir_all(&start_menu);
    let clean_name = config
        .name
        .replace(['\\', '/', ':', '*', '?', '"', '<', '>', '|'], "");
    let lnk_path = start_menu.join(format!("{clean_name}.lnk"));

    #[cfg(windows)]
    {
        let ico_opt = if ico_path.exists() { Some(ico_path) } else { None };
        create_shortcut_native(&lnk_path, exe_path, install_dir, ico_opt);

        if create_desktop_shortcut {
            if let Ok(profile) = std::env::var("USERPROFILE") {
                let desktop_lnk = PathBuf::from(profile)
                    .join("Desktop")
                    .join(format!("{clean_name}.lnk"));
                create_shortcut_native(&desktop_lnk, exe_path, install_dir, ico_opt);
            }
        }

        let uninstall_cmd = format!("\"{}\" --uninstall {}", uninstall_exe.display(), slug);
        let install_loc = install_dir.display().to_string();
        let ico_str = ico_opt.map(|p| p.display().to_string());
        write_uninstall_registry_native(
            slug,
            &config.name,
            &config.author,
            &install_loc,
            &uninstall_cmd,
            ico_str.as_deref(),
        );
    }
    let _ = (lnk_path, exe_path, uninstall_exe, create_desktop_shortcut);
}

/// Bouwt een complete app-map (`<AppSlug>.exe`, `app-config.json`, en optioneel `app.ico`).
pub fn build_app_bundle(
    config: &AppConfig,
    runtime_exe_path: &Path,
    out_dir: &Path,
) -> Result<PathBuf, String> {
    if !runtime_exe_path.exists() {
        return Err(format!(
            "Rusty Runtime niet gevonden op: {}",
            runtime_exe_path.display()
        ));
    }

    fs::create_dir_all(out_dir)
        .map_err(|e| format!("Kan uitvoermap niet aanmaken: {e}"))?;

    let slug = slugify(&config.name);
    let target_exe = out_dir.join(format!("{slug}.exe"));
    if target_exe.exists() {
        let _ = hidden_cmd("taskkill")
            .args(["/F", "/IM", &format!("{slug}.exe")])
            .output();
        std::thread::sleep(std::time::Duration::from_millis(250));
    }
    let runtime_bytes = fs::read(runtime_exe_path)
        .map_err(|e| format!("Kan runtime executable niet lezen: {e}"))?;
    write_with_retry(&target_exe, &runtime_bytes)
        .map_err(|e| format!("Kan runtime executable niet kopiëren: {e}"))?;

    // Kopieer RustyWebRender.exe (gedeelde render-host) naar %LOCALAPPDATA%\RustyWeb\ als die naast runtime staat
    if let Some(src_dir) = runtime_exe_path.parent() {
        let render_src = src_dir.join("RustyWebRender.exe");
        if render_src.exists() {
            if let Ok(local_app) = std::env::var("LOCALAPPDATA") {
                let dst_dir = Path::new(&local_app).join("RustyWeb");
                let _ = fs::create_dir_all(&dst_dir);
                let render_dst = dst_dir.join("RustyWebRender.exe");
                if let Ok(rb) = fs::read(&render_src) {
                    let _ = fs::write(&render_dst, rb);
                }
            }
        }
    }

    let (saved_config, ico_bytes) = prepare_config_and_ico(config);
    if let Some(bytes) = ico_bytes {
        let _ = fs::write(out_dir.join("app.ico"), &bytes);
        let _ = embed_ico_into_exe(&target_exe, &bytes);
    }
    saved_config.save_to_file(&out_dir.join("app-config.json"))?;

    Ok(target_exe)
}

/// Installeert de app direct naar `%LOCALAPPDATA%\Programs\RustyWeb\<AppSlug>\`
/// inclusief echte `Uninstall.exe`, Startmenu-snelkoppeling en Windows Uninstall-registratie.
pub fn install_directly(
    config: &AppConfig,
    runtime_exe_path: &Path,
    installer_stub_path: &Path,
    create_desktop_shortcut: bool,
) -> Result<PathBuf, String> {
    if !installer_stub_path.exists() {
        return Err(format!(
            "Rusty Installer stub niet gevonden op: {}",
            installer_stub_path.display()
        ));
    }

    let local_app_data = std::env::var("LOCALAPPDATA")
        .map_err(|_| "LOCALAPPDATA omgevingsvariabele ontbreekt".to_string())?;
    let slug = slugify(&config.name);
    let install_dir = PathBuf::from(&local_app_data)
        .join("Programs")
        .join("RustyWeb")
        .join(&slug);

    let exe_path = build_app_bundle(config, runtime_exe_path, &install_dir)?;
    let ico_path = install_dir.join("app.ico");
    let uninstall_exe = install_dir.join("Uninstall.exe");
    fs::copy(installer_stub_path, &uninstall_exe)
        .map_err(|e| format!("Kan Uninstall.exe niet aanmaken: {e}"))?;

    register_windows_app(
        config,
        &slug,
        &install_dir,
        &exe_path,
        &ico_path,
        &uninstall_exe,
        create_desktop_shortcut,
    );
    Ok(exe_path)
}

/// Bouwt één losse, zelfstandige `<AppSlug>-Setup.exe` installer (self-extracting Rust GUI-installer).
pub fn save_installer(
    config: &AppConfig,
    runtime_exe_path: &Path,
    installer_stub_path: &Path,
    output_exe_path: &Path,
) -> Result<PathBuf, String> {
    if !runtime_exe_path.exists() {
        return Err(format!(
            "Rusty Runtime niet gevonden op: {}",
            runtime_exe_path.display()
        ));
    }
    if !installer_stub_path.exists() {
        return Err(format!(
            "Rusty Installer stub niet gevonden op: {}",
            installer_stub_path.display()
        ));
    }

    let stub_bytes = fs::read(installer_stub_path)
        .map_err(|e| format!("Kan installer stub niet lezen: {e}"))?;
    let runtime_bytes = fs::read(runtime_exe_path)
        .map_err(|e| format!("Kan runtime niet lezen: {e}"))?;

    let (saved_config, ico_bytes) = prepare_config_and_ico(config);
    let payload = InstallerPayload {
        config: saved_config,
        runtime_bytes_b64: BASE64.encode(&runtime_bytes),
        ico_bytes_b64: ico_bytes.map(|b| BASE64.encode(&b)),
    };
    let payload_json = serde_json::to_vec(&payload)
        .map_err(|e| format!("Kon payload niet serialiseren: {e}"))?;

    let mut out_bytes = Vec::with_capacity(stub_bytes.len() + payload_json.len() + 18);
    out_bytes.extend_from_slice(&stub_bytes);
    out_bytes.extend_from_slice(&payload_json);
    out_bytes.extend_from_slice(&(payload_json.len() as u64).to_le_bytes());
    out_bytes.extend_from_slice(INSTALLER_MAGIC);

    fs::write(output_exe_path, out_bytes)
        .map_err(|e| format!("Kan Setup.exe niet opslaan: {e}"))?;

    Ok(output_exe_path.to_path_buf())
}

/// Leest de ingebouwde `InstallerPayload` uit een self-extracting `Setup.exe`.
/// Retourneert `(schone_stub_bytes, payload)`.
pub fn read_embedded_payload(exe_path: &Path) -> Result<(Vec<u8>, InstallerPayload), String> {
    let data = fs::read(exe_path)
        .map_err(|e| format!("Kan installer niet lezen: {e}"))?;
    if data.len() < 18 {
        return Err("Geen geldige installer-data.".to_string());
    }
    let magic_start = data.len() - 10;
    if &data[magic_start..] != INSTALLER_MAGIC {
        return Err("Geen RUSTYINST1 marker gevonden in installer.".to_string());
    }
    let len_start = magic_start - 8;
    let mut len_buf = [0u8; 8];
    len_buf.copy_from_slice(&data[len_start..magic_start]);
    let payload_len = u64::from_le_bytes(len_buf) as usize;
    if payload_len > len_start {
        return Err("Ongeldige payload-lengte.".to_string());
    }
    let payload_start = len_start - payload_len;
    let payload: InstallerPayload = serde_json::from_slice(&data[payload_start..len_start])
        .map_err(|e| format!("Ongeldige installer-payload: {e}"))?;
    let stub_bytes = data[..payload_start].to_vec();
    Ok((stub_bytes, payload))
}

fn write_with_retry(path: &Path, bytes: &[u8]) -> Result<(), std::io::Error> {
    let mut last_err = None;
    for attempt in 0..6 {
        match fs::write(path, bytes) {
            Ok(()) => return Ok(()),
            Err(e) => {
                last_err = Some(e);
                if attempt < 5 {
                    std::thread::sleep(std::time::Duration::from_millis(250));
                }
            }
        }
    }
    Err(last_err.unwrap())
}

/// Installeert een app vanuit een `InstallerPayload` (aangeroepen door `Setup.exe`).
pub fn install_from_payload(
    payload: &InstallerPayload,
    stub_bytes: &[u8],
    create_desktop_shortcut: bool,
) -> Result<PathBuf, String> {
    let local_app_data = std::env::var("LOCALAPPDATA")
        .map_err(|_| "LOCALAPPDATA omgevingsvariabele ontbreekt".to_string())?;
    let slug = slugify(&payload.config.name);
    let install_dir = PathBuf::from(&local_app_data)
        .join("Programs")
        .join("RustyWeb")
        .join(&slug);
    fs::create_dir_all(&install_dir)
        .map_err(|e| format!("Kan installatiemap niet aanmaken: {e}"))?;

    let runtime_bytes = BASE64
        .decode(payload.runtime_bytes_b64.trim())
        .map_err(|e| format!("Ongeldige runtime-data: {e}"))?;
    let exe_path = install_dir.join(format!("{slug}.exe"));
    write_with_retry(&exe_path, &runtime_bytes)
        .map_err(|e| format!("Kan app executable niet schrijven: {e}"))?;

    let ico_path = install_dir.join("app.ico");
    if let Some(ref ico_b64) = payload.ico_bytes_b64 {
        if let Ok(ico_bytes) = BASE64.decode(ico_b64.trim()) {
            let _ = fs::write(&ico_path, &ico_bytes);
            let _ = embed_ico_into_exe(&exe_path, &ico_bytes);
        }
    }

    payload
        .config
        .save_to_file(&install_dir.join("app-config.json"))?;

    let uninstall_exe = install_dir.join("Uninstall.exe");
    write_with_retry(&uninstall_exe, stub_bytes)
        .map_err(|e| format!("Kan Uninstall.exe niet schrijven: {e}"))?;

    register_windows_app(
        &payload.config,
        &slug,
        &install_dir,
        &exe_path,
        &ico_path,
        &uninstall_exe,
        create_desktop_shortcut,
    );
    Ok(exe_path)
}

/// Verwijdert een geïnstalleerde Rusty Web app volledig (aangeroepen door `Uninstall.exe --uninstall <slug>`).
pub fn run_uninstall(slug: &str) -> Result<(), String> {
    let local_app_data = std::env::var("LOCALAPPDATA")
        .map_err(|_| "LOCALAPPDATA omgevingsvariabele ontbreekt".to_string())?;
    let install_dir = PathBuf::from(&local_app_data)
        .join("Programs")
        .join("RustyWeb")
        .join(slug);
    let profile_dir = PathBuf::from(&local_app_data)
        .join("RustyWeb")
        .join("Profiles")
        .join(slug);

    // 1. Sluit de app als deze nog draait (zonder terminal-flits)
    let _ = hidden_cmd("taskkill")
        .args(["/F", "/IM", &format!("{slug}.exe")])
        .output();

    // 2. Verwijder Startmenu snelkoppeling (op basis van DisplayName of slug)
    let uninstall_key = format!(
        "HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\RustyWeb_{slug}"
    );
    let programs_root = std::env::var("APPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(|_| PathBuf::from(&local_app_data))
        .join("Microsoft")
        .join("Windows")
        .join("Start Menu")
        .join("Programs");
    let legacy_dir = programs_root.join("Rusty Web");

    let cfg_path = install_dir.join("app-config.json");
    if let Ok(cfg) = AppConfig::load_from_file(&cfg_path) {
        let clean_name = cfg
            .name
            .replace(['\\', '/', ':', '*', '?', '"', '<', '>', '|'], "");
        let _ = fs::remove_file(programs_root.join(format!("{clean_name}.lnk")));
        let _ = fs::remove_file(legacy_dir.join(format!("{clean_name}.lnk")));
        if let Ok(profile) = std::env::var("USERPROFILE") {
            let _ = fs::remove_file(PathBuf::from(profile).join("Desktop").join(format!("{clean_name}.lnk")));
        }
    }
    let _ = fs::remove_file(programs_root.join(format!("{slug}.lnk")));
    let _ = fs::remove_file(legacy_dir.join(format!("{slug}.lnk")));
    if let Ok(profile) = std::env::var("USERPROFILE") {
        let _ = fs::remove_file(PathBuf::from(profile).join("Desktop").join(format!("{slug}.lnk")));
    }

    // 3. Verwijder profiel & Windows Uninstall registerentry (native Win32, geen reg.exe!)
    if profile_dir.exists() {
        let _ = fs::remove_dir_all(&profile_dir);
    }
    #[cfg(windows)]
    delete_uninstall_registry_native(slug);
    let _ = uninstall_key;

    // 4. Verwijder bestanden direct en plan overblijvende map op voor opschonen bij reboot (geen PowerShell!)
    if install_dir.exists() {
        if let Ok(entries) = fs::read_dir(&install_dir) {
            for entry in entries.flatten() {
                let p = entry.path();
                if p.file_name().and_then(|n| n.to_str()) == Some("Uninstall.exe") {
                    continue;
                }
                let _ = if p.is_dir() {
                    fs::remove_dir_all(&p)
                } else {
                    fs::remove_file(&p)
                };
            }
        }
        #[cfg(windows)]
        {
            use windows::Win32::Storage::FileSystem::{MOVEFILE_DELAY_UNTIL_REBOOT, MoveFileExW};
            use windows::core::HSTRING;
            let uninstall_path = install_dir.join("Uninstall.exe");
            unsafe {
                let _ = MoveFileExW(
                    &HSTRING::from(uninstall_path.to_string_lossy().as_ref()),
                    None,
                    MOVEFILE_DELAY_UNTIL_REBOOT,
                );
                let _ = MoveFileExW(
                    &HSTRING::from(install_dir.to_string_lossy().as_ref()),
                    None,
                    MOVEFILE_DELAY_UNTIL_REBOOT,
                );
            }
        }
    }

    Ok(())
}
