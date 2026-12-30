use serde::{Deserialize, Serialize};
use std::path::Path;

pub const DEFAULT_USER_AGENT: &str = "";

pub fn default_user_agent() -> String {
    DEFAULT_USER_AGENT.to_string()
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(tag = "type", rename_all = "lowercase")]
pub enum NetworkRule {
    Block {
        pattern: String,
    },
    Redirect {
        pattern: String,
        target: String,
    },
    Header {
        pattern: String,
        name: String,
        value: String,
    },
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct Patch {
    pub id: String,
    pub name: String,
    #[serde(default)]
    pub description: String,
    #[serde(default)]
    pub author: String,
    #[serde(default = "default_version")]
    pub version: String,
    #[serde(default = "default_app_source")]
    pub source: String,
    #[serde(default = "default_category")]
    pub category: String,
    #[serde(default = "default_enabled")]
    pub enabled: bool,
    #[serde(default = "default_matches")]
    pub matches: Vec<String>,
    #[serde(default)]
    pub js: Option<String>,
    #[serde(default)]
    pub css: Option<String>,
    #[serde(default)]
    pub topbar_css: Option<String>,
    #[serde(default)]
    pub network: Vec<NetworkRule>,
}

fn default_version() -> String {
    "1.0.0".to_string()
}

fn default_category() -> String {
    "universeel".to_string()
}

fn default_enabled() -> bool {
    true
}

fn default_matches() -> Vec<String> {
    vec!["*".to_string()]
}

impl Patch {
    pub fn matches_url(&self, url: &str) -> bool {
        if self.matches.is_empty() {
            return true;
        }
        let url_lower = url.to_lowercase();
        self.matches.iter().any(|pattern| {
            let p = pattern.trim().to_lowercase();
            if p == "*" || p.is_empty() {
                return true;
            }
            wildcard_match(&p, &url_lower)
        })
    }
}

pub fn wildcard_match(pattern: &str, text: &str) -> bool {
    let parts: Vec<&str> = pattern.split('*').collect();
    if parts.len() == 1 {
        return text.contains(pattern);
    }
    let mut pos = 0;
    for (i, part) in parts.iter().enumerate() {
        if part.is_empty() {
            continue;
        }
        if i == 0 {
            if !text.starts_with(part) {
                return false;
            }
            pos = part.len();
        } else if i == parts.len() - 1 {
            if !text[pos..].ends_with(part) {
                return false;
            }
        } else if let Some(found) = text[pos..].find(part) {
            pos += found + part.len();
        } else {
            return false;
        }
    }
    true
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct TopbarConfig {
    #[serde(default = "default_true")]
    pub show_logo: bool,
    #[serde(default = "default_true")]
    pub show_border: bool,
    #[serde(default)]
    pub adaptive_color: bool,
    #[serde(default = "default_topbar_bg")]
    pub bg_color: String,
    #[serde(default = "default_topbar_bg")]
    pub bg_color_dark: String,
    #[serde(default = "default_topbar_bg_light")]
    pub bg_color_light: String,
    #[serde(default = "default_topbar_fg")]
    pub fg_color: String,
    #[serde(default)]
    pub pip_button: bool,
    #[serde(default)]
    pub fullscreen_button: bool,
}

fn default_true() -> bool {
    true
}

fn default_profile_id() -> String {
    "default".to_string()
}

fn default_app_source() -> String {
    "builder".to_string()
}

fn default_legacy_runtime_version() -> String {
    "1.0".to_string()
}

fn default_topbar_bg() -> String {
    "#111114".to_string()
}

fn default_topbar_bg_light() -> String {
    "#f4f4f6".to_string()
}

fn default_topbar_fg() -> String {
    "#f2f2f5".to_string()
}

impl Default for TopbarConfig {
    fn default() -> Self {
        Self {
            show_logo: true,
            show_border: true,
            adaptive_color: false,
            bg_color: default_topbar_bg(),
            bg_color_dark: default_topbar_bg(),
            bg_color_light: default_topbar_bg_light(),
            fg_color: default_topbar_fg(),
            pip_button: false,
            fullscreen_button: false,
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AppConfig {
    pub name: String,
    pub author: String,
    pub url: String,
    #[serde(default)]
    pub logo_data_url: Option<String>,
    #[serde(default)]
    pub logo_file: Option<String>,
    #[serde(default = "default_user_agent")]
    pub user_agent: String,
    #[serde(default)]
    pub tabs_enabled: bool,
    #[serde(default)]
    pub topbar: TopbarConfig,
    #[serde(default = "default_true")]
    pub single_instance: bool,
    #[serde(default = "default_true")]
    pub remember_window_state: bool,
    #[serde(default)]
    pub open_external_links_in_browser: bool,
    #[serde(default = "default_app_source")]
    pub source: String,
    #[serde(default = "default_legacy_runtime_version")]
    pub runtime_version: String,
    #[serde(default)]
    pub package_hash: Option<String>,
    #[serde(default = "default_profile_id")]
    pub profile_id: String,
    #[serde(default)]
    pub multi_profile_prompt: bool,
    #[serde(default)]
    pub patches: Vec<Patch>,
    #[serde(default)]
    pub github_repos: Vec<String>,
}

impl Default for AppConfig {
    fn default() -> Self {
        Self {
            name: "Mica App".to_string(),
            author: "Mica Frame".to_string(),
            url: "https://example.com".to_string(),
            logo_data_url: None,
            logo_file: None,
            user_agent: default_user_agent(),
            tabs_enabled: false,
            topbar: TopbarConfig::default(),
            single_instance: true,
            remember_window_state: true,
            open_external_links_in_browser: false,
            source: default_app_source(),
            runtime_version: "2.0.1".to_string(),
            package_hash: None,
            profile_id: default_profile_id(),
            multi_profile_prompt: false,
            patches: builtin_patches(),
            github_repos: Vec::new(),
        }
    }
}

impl AppConfig {
    pub fn load_from_file(path: &Path) -> Result<Self, String> {
        let content = std::fs::read_to_string(path)
            .map_err(|e| format!("Kan app-config.json niet lezen: {e}"))?;
        serde_json::from_str(&content)
            .map_err(|e| format!("Ongeldige app-config.json: {e}"))
    }

    pub fn save_to_file(&self, path: &Path) -> Result<(), String> {
        let json = serde_json::to_string_pretty(self)
            .map_err(|e| format!("Serialisatie mislukt: {e}"))?;
        std::fs::write(path, json)
            .map_err(|e| format!("Kan app-config.json niet opslaan: {e}"))
    }

    pub fn combined_topbar_css(&self) -> String {
        self.patches
            .iter()
            .filter(|p| p.enabled)
            .filter_map(|p| p.topbar_css.as_deref())
            .collect::<Vec<_>>()
            .join("\n\n")
    }

    pub fn enabled_js_for_url(&self, url: &str) -> Vec<String> {
        self.patches
            .iter()
            .filter(|p| p.enabled && p.matches_url(url))
            .filter_map(|p| p.js.clone())
            .collect()
    }

    pub fn enabled_css_for_url(&self, url: &str) -> Vec<String> {
        self.patches
            .iter()
            .filter(|p| p.enabled && p.matches_url(url))
            .filter_map(|p| p.css.clone())
            .collect()
    }

    pub fn enabled_network_rules(&self) -> Vec<&NetworkRule> {
        self.patches
            .iter()
            .filter(|p| p.enabled)
            .flat_map(|p| p.network.iter())
            .collect()
    }

    pub fn is_rusty_adblock_enabled(&self) -> bool {
        self.has_patch_enabled("rusty-adblock")
    }

    pub fn has_patch_enabled(&self, id: &str) -> bool {
        self.patches.iter().any(|p| p.enabled && p.id == id)
    }
}

/// Standaard ingebouwde patches van Rusty Web (Universeel & Site specifiek).
pub fn builtin_patches() -> Vec<Patch> {
    vec![
        // === UNIVERSEEL ===
        Patch {
            id: "rusty-adblock".to_string(),
            name: "Rusty Adblock".to_string(),
            description: "Blokkeert advertenties, trackers en banners op basis van uBlock / EasyList filterlijsten.".to_string(),
            author: "Rusty Web".to_string(),
            version: "1.0.0".to_string(),
            source: "builtin".to_string(),
            category: "universeel".to_string(),
            enabled: false,
            matches: vec!["*".to_string()],
            js: None,
            css: None,
            topbar_css: None,
            network: vec![],
        },
        Patch {
            id: "rusty-scrollbars".to_string(),
            name: "Rusty Scrollbalken".to_string(),
            description: "Geeft elke website dezelfde strakke, dunne donkere scrollbalk als Rusty Studio.".to_string(),
            author: "Rusty Web".to_string(),
            version: "1.0.0".to_string(),
            source: "builtin".to_string(),
            category: "universeel".to_string(),
            enabled: false,
            matches: vec!["*".to_string()],
            js: None,
            css: Some(
                r#"html, body, * {
  scrollbar-width: thin !important;
  scrollbar-color: rgba(255, 255, 255, 0.22) transparent !important;
}
::-webkit-scrollbar { width: 8px !important; height: 8px !important; }
::-webkit-scrollbar-track { background: transparent !important; }
::-webkit-scrollbar-thumb { background: rgba(255, 255, 255, 0.18) !important; border-radius: 9999px !important; border: 2px solid transparent !important; background-clip: content-box !important; }
::-webkit-scrollbar-thumb:hover { background: rgba(255, 255, 255, 0.32) !important; border: 2px solid transparent !important; background-clip: content-box !important; }"#
                    .to_string(),
            ),
            topbar_css: None,
            network: vec![],
        },
        Patch {
            id: "hide-scrollbars".to_string(),
            name: "Scrollbalken verbergen".to_string(),
            description: "Verbergt alle scrollbalken op elke website (scrollen werkt nog steeds).".to_string(),
            author: "Rusty Web".to_string(),
            version: "1.0.0".to_string(),
            source: "builtin".to_string(),
            category: "universeel".to_string(),
            enabled: false,
            matches: vec!["*".to_string()],
            js: None,
            css: Some(
                r#"html, body, * { scrollbar-width: none !important; -ms-overflow-style: none !important; }
::-webkit-scrollbar { display: none !important; width: 0 !important; height: 0 !important; }"#
                    .to_string(),
            ),
            topbar_css: None,
            network: vec![],
        },
        Patch {
            id: "force-copy-contextmenu".to_string(),
            name: "Kopiëren & Rechtermuisklik forceren".to_string(),
            description: "Heft blokkades op tekst selecteren, kopiëren en rechtermuisklik op.".to_string(),
            author: "Rusty Web".to_string(),
            version: "1.0.0".to_string(),
            source: "builtin".to_string(),
            category: "universeel".to_string(),
            enabled: false,
            matches: vec!["*".to_string()],
            js: Some(
                r#"['copy', 'cut', 'paste', 'contextmenu', 'selectstart'].forEach(ev => {
  window.addEventListener(ev, e => e.stopPropagation(), true);
});"#
                    .to_string(),
            ),
            css: Some(
                "* { user-select: text !important; -webkit-user-select: text !important; }".to_string(),
            ),
            topbar_css: None,
            network: vec![],
        },
        Patch {
            id: "external-links-browser".to_string(),
            name: "Externe links in standaard browser".to_string(),
            description: "Opent links naar andere websites in je standaard browser in plaats van in deze app.".to_string(),
            author: "Rusty Web".to_string(),
            version: "1.0.0".to_string(),
            source: "builtin".to_string(),
            category: "universeel".to_string(),
            enabled: false,
            matches: vec!["*".to_string()],
            js: None,
            css: None,
            topbar_css: None,
            network: vec![],
        },
        // === SITE SPECIFIEK ===
        Patch {
            id: "youtube-sponsorblock".to_string(),
            name: "SponsorBlock".to_string(),
            description: "Slaat automatisch gesponsorde segmenten, intro's, outro's en zelfpromotie over via de SponsorBlock API.".to_string(),
            author: "Rusty Web".to_string(),
            version: "1.0.0".to_string(),
            source: "builtin".to_string(),
            category: "site-specifiek".to_string(),
            enabled: false,
            matches: vec!["*youtube.com*".to_string(), "*music.youtube.com*".to_string()],
            js: Some(
                r#"(function() {
  const SB_COLORS = {
    sponsor: '#00d400',
    selfpromo: '#ffff00',
    interaction: '#cc00ff',
    intro: '#00ffff',
    outro: '#0202ed',
    preview: '#008fd6',
    music_offtopic: '#ff9900',
    filler: '#7300ff',
    exclusive_access: '#008a5c'
  };
  const SB_LABELS = {
    sponsor: 'Sponsor',
    selfpromo: 'Zelfpromotie',
    interaction: 'Interactie',
    intro: 'Intro',
    outro: 'Outro',
    preview: 'Preview',
    music_offtopic: 'Niet-muziek',
    filler: 'Opvulling',
    exclusive_access: 'Exclusieve toegang'
  };

  let currentVideoId = null;
  let segments = [];
  let skippedUUIDs = new Set();
  let lastRenderKey = '';
  let sbMutedByUs = false;
  let prevMuted = false;

  const getVideoId = () => {
    try {
      const sp = new URLSearchParams(location.search);
      const v = sp.get('v');
      if (v) return v;
      const m = location.pathname.match(/\/shorts\/([a-zA-Z0-9_-]{11})/);
      return m ? m[1] : null;
    } catch { return null; }
  };

  const clearBarSegments = () => {
    document.querySelectorAll('.rusty-sb-seg-bar, .rusty-sb-full-badge').forEach((el) => el.remove());
    lastRenderKey = '';
  };

  const renderFullVideoBadges = () => {
    const fullSegs = segments.filter((s) => s.actionType === 'full');
    if (!fullSegs.length) return;
    const titleEl =
      document.querySelector('h1.ytd-watch-metadata') ||
      document.querySelector('.title.ytmusic-player-bar');
    if (!titleEl) return;
    if (titleEl.querySelector('.rusty-sb-full-badge')) return;
    fullSegs.forEach((s) => {
      const color = SB_COLORS[s.category] || '#00d400';
      const label = SB_LABELS[s.category] || s.category;
      const badge = document.createElement('span');
      badge.className = 'rusty-sb-full-badge';
      badge.textContent = `Volledige video: ${label}`;
      badge.style.cssText = `display:inline-flex;align-items:center;margin-left:8px;padding:2px 10px;border-radius:9999px;background:${color};color:#000;font-size:12px;font-weight:700;vertical-align:middle;line-height:1.4;`;
      titleEl.appendChild(badge);
    });
  };

  const renderProgressBarSegments = (video) => {
    if (!video || !video.duration || !isFinite(video.duration)) return;
    const dur = video.duration;
    const bar =
      document.querySelector('.ytp-progress-list') ||
      document.querySelector('#progress-bar .slider-knob-inner')?.parentElement ||
      document.querySelector('tp-yt-paper-slider#progress-bar #sliderContainer') ||
      document.querySelector('#progress-bar');
    if (!bar) return;

    const key = `${currentVideoId}:${Math.round(dur)}:${segments.length}`;
    if (key === lastRenderKey && bar.querySelector('.rusty-sb-seg-bar')) return;
    lastRenderKey = key;

    bar.querySelectorAll('.rusty-sb-seg-bar').forEach((el) => el.remove());
    const cs = getComputedStyle(bar);
    if (cs.position === 'static') bar.style.position = 'relative';

    segments.forEach((s) => {
      const seg = s.segment || [];
      if (seg.length !== 2) return;
      const startPct = Math.max(0, Math.min(100, (seg[0] / dur) * 100));
      const endPct = Math.max(startPct, Math.min(100, (seg[1] / dur) * 100));
      const widthPct = endPct - startPct;
      if (widthPct <= 0.05) return;

      const el = document.createElement('div');
      el.className = 'rusty-sb-seg-bar';
      const color = SB_COLORS[s.category] || '#00d400';
      const label = SB_LABELS[s.category] || s.category;
      el.title = `SponsorBlock: ${label}`;
      el.style.cssText = `position:absolute;top:0;bottom:0;left:${startPct}%;width:${widthPct}%;background:${color};opacity:0.85;z-index:35;pointer-events:none;border-radius:1px;`;
      bar.appendChild(el);
    });
  };

  window.__rustySponsorBlockSegments = (vid, data) => {
    if (vid === currentVideoId && Array.isArray(data)) {
      segments = data;
      lastRenderKey = '';
      renderProgressBarSegments(document.querySelector('video'));
    }
  };

  const requestSegments = (vid) => {
    if (!vid || vid === currentVideoId) return;
    currentVideoId = vid;
    segments = [];
    skippedUUIDs = new Set();
    clearBarSegments();
    if (window.ipc && typeof window.ipc.postMessage === 'function') {
      window.ipc.postMessage(JSON.stringify({ cmd: 'sponsorblock_fetch', video_id: vid }));
    }
  };

  const showSkipToast = (segObj) => {
    const color = SB_COLORS[segObj.category] || '#00d400';
    const label = SB_LABELS[segObj.category] || segObj.category || 'Segment';
    let el = document.getElementById('rusty-sb-toast');
    if (!el) {
      el = document.createElement('div');
      el.id = 'rusty-sb-toast';
      el.style.cssText = 'position:fixed;bottom:72px;right:24px;z-index:2147483647;display:flex;align-items:center;gap:10px;background:#111114;color:#f2f2f5;border:1px solid #26262e;border-radius:9999px;padding:8px 10px 8px 14px;font-family:"DM Sans",system-ui,sans-serif;font-size:13px;font-weight:500;box-shadow:0 12px 32px rgba(0,0,0,0.6);transition:opacity 180ms ease;';
      (document.body || document.documentElement).appendChild(el);
    }
    el.innerHTML = '';

    const dot = document.createElement('span');
    dot.style.cssText = `width:10px;height:10px;border-radius:9999px;background:${color};flex-shrink:0;`;
    el.appendChild(dot);

    const text = document.createElement('span');
    text.textContent = `${label} overgeslagen`;
    el.appendChild(text);

    const undoBtn = document.createElement('button');
    undoBtn.type = 'button';
    undoBtn.textContent = 'Ongedaan maken';
    undoBtn.style.cssText = 'height:26px;padding:0 12px;border-radius:9999px;border:1px solid #32323c;background:#1f1f24;color:#fff;font-family:inherit;font-size:12px;font-weight:500;cursor:pointer;';
    undoBtn.addEventListener('click', () => {
      const video = document.querySelector('video');
      if (video && segObj.segment) {
        video.currentTime = segObj.segment[0];
      }
      el.style.opacity = '0';
      el.style.pointerEvents = 'none';
    });
    el.appendChild(undoBtn);

    el.style.opacity = '1';
    el.style.pointerEvents = 'auto';
    clearTimeout(el._t);
    el._t = setTimeout(() => {
      el.style.opacity = '0';
      el.style.pointerEvents = 'none';
    }, 4500);
  };

  setInterval(() => {
    const vid = getVideoId();
    if (!vid) {
      if (currentVideoId) {
        currentVideoId = null;
        segments = [];
        clearBarSegments();
      }
      return;
    }
    if (vid !== currentVideoId) requestSegments(vid);
    const video = document.querySelector('video');
    if (!video || !segments.length) return;
    renderProgressBarSegments(video);
    renderFullVideoBadges();
    const t = video.currentTime;
    let inMuteSeg = false;
    for (const s of segments) {
      const action = s.actionType || 'skip';
      if (action === 'full' || action === 'poi') continue;
      const seg = s.segment || [];
      if (seg.length !== 2) continue;

      if (action === 'mute') {
        if (t >= seg[0] && t < seg[1]) {
          inMuteSeg = true;
          if (!sbMutedByUs) {
            prevMuted = video.muted;
            video.muted = true;
            sbMutedByUs = true;
          }
        }
        continue;
      }

      const uuid = s.UUID || `${s.category}:${seg.join('-')}`;
      if (skippedUUIDs.has(uuid)) continue;
      if (t >= seg[0] && t < seg[1] - 0.35) {
        skippedUUIDs.add(uuid);
        video.currentTime = seg[1];
        showSkipToast(s);
        break;
      }
    }
    if (!inMuteSeg && sbMutedByUs) {
      video.muted = prevMuted;
      sbMutedByUs = false;
    }
  }, 300);
})();"#
                    .to_string(),
            ),
            css: None,
            topbar_css: None,
            network: vec![],
        },
        Patch {
            id: "youtube-hide-shorts".to_string(),
            name: "YouTube Shorts verbergen".to_string(),
            description: "Verwijdert Shorts uit de homepage, zoekresultaten en zijbalk.".to_string(),
            author: "Rusty Web".to_string(),
            version: "1.0.0".to_string(),
            source: "builtin".to_string(),
            category: "site-specifiek".to_string(),
            enabled: false,
            matches: vec!["*youtube.com*".to_string()],
            js: None,
            css: Some(
                r#"ytd-rich-section-renderer:has(ytd-rich-shelf-renderer[is-shorts]),
ytd-reel-shelf-renderer,
ytd-guide-entry-renderer:has(a[title="Shorts"]),
ytd-mini-guide-entry-renderer[aria-label="Shorts"],
yt-tab-shape[tab-title="Shorts"] { display: none !important; }"#
                    .to_string(),
            ),
            topbar_css: None,
            network: vec![],
        },
        Patch {
            id: "pip-mode".to_string(),
            name: "Picture-in-Picture".to_string(),
            description: "Voegt Picture-in-Picture toe aan het titelbalkmenu, rechtermuisknopmenu en Ctrl+Shift+P.".to_string(),
            author: "Mica Frame".to_string(),
            version: "1.0.0".to_string(),
            source: "builtin".to_string(),
            category: "universeel".to_string(),
            enabled: false,
            matches: vec!["*".to_string()],
            js: None,
            css: None,
            topbar_css: None,
            network: vec![],
        },
        Patch {
            id: "fullscreen-mode".to_string(),
            name: "Volledig scherm".to_string(),
            description: "Voegt Volledig scherm toe aan het titelbalkmenu, rechtermuisknopmenu en F11.".to_string(),
            author: "Mica Frame".to_string(),
            version: "1.0.0".to_string(),
            source: "builtin".to_string(),
            category: "universeel".to_string(),
            enabled: false,
            matches: vec!["*".to_string()],
            js: None,
            css: None,
            topbar_css: None,
            network: vec![],
        },
    ]
}
