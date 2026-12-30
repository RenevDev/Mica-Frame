use crate::config::{NetworkRule, Patch};
use serde::Deserialize;

#[derive(Debug, Deserialize)]
struct GitHubManifest {
    #[serde(default)]
    patches: Vec<GitHubPatchEntry>,
}

#[derive(Debug, Deserialize)]
struct GitHubPatchEntry {
    id: String,
    name: String,
    #[serde(default)]
    description: String,
    #[serde(default)]
    author: String,
    #[serde(default = "default_version")]
    version: String,
    #[serde(default = "default_matches")]
    matches: Vec<String>,
    #[serde(default)]
    js: Option<String>,
    #[serde(default)]
    css: Option<String>,
    #[serde(default)]
    topbar_css: Option<String>,
    #[serde(default)]
    network: Vec<NetworkRule>,
}

fn default_version() -> String {
    "1.0.0".to_string()
}

fn default_matches() -> Vec<String> {
    vec!["*".to_string()]
}

/// Zet een GitHub URL of `owner/repo` om naar `(owner, repo)`.
pub fn parse_github_repo(input: &str) -> Result<(String, String), String> {
    let trimmed = input.trim().trim_end_matches('/');
    let path = if let Some(rest) = trimmed.strip_prefix("https://github.com/") {
        rest
    } else if let Some(rest) = trimmed.strip_prefix("http://github.com/") {
        rest
    } else if let Some(rest) = trimmed.strip_prefix("github.com/") {
        rest
    } else {
        trimmed
    };
    let path = path.trim_end_matches(".git");
    let parts: Vec<&str> = path.split('/').filter(|s| !s.is_empty()).collect();
    if parts.len() < 2 {
        return Err(format!(
            "Ongeldige GitHub repository '{}'. Gebruik 'gebruiker/repo' of een GitHub URL.",
            input
        ));
    }
    Ok((parts[0].to_string(), parts[1].to_string()))
}

fn fetch_text(url: &str) -> Result<String, String> {
    let resp = ureq::get(url)
        .set("User-Agent", "RustyWeb/1.0")
        .call()
        .map_err(|e| format!("Kan {url} niet ophalen: {e}"))?;
    resp.into_string()
        .map_err(|e| format!("Kon antwoord van {url} niet lezen: {e}"))
}

fn resolve_optional_asset(base_raw: &str, value: Option<String>) -> Option<String> {
    let val = value?.trim().to_string();
    if val.is_empty() {
        return None;
    }
    // Als het op een bestandsnaam/pad lijkt (geen newlines, kort, eindigt op .js/.css), haal op van GitHub
    let looks_like_path = !val.contains('\n')
        && (val.ends_with(".js") || val.ends_with(".css") || val.starts_with("./") || val.starts_with("patches/"));
    if looks_like_path {
        let rel = val.trim_start_matches("./").trim_start_matches('/');
        let url = format!("{base_raw}/{rel}");
        if let Ok(content) = fetch_text(&url) {
            return Some(content);
        }
    }
    Some(val)
}

/// Haalt `rusty-patches.json` op uit een GitHub-repository (probeert eerst `main`, daarna `master`).
pub fn fetch_github_patches(repo_input: &str) -> Result<Vec<Patch>, String> {
    let (owner, repo) = parse_github_repo(repo_input)?;
    let branches = ["main", "master"];

    let mut manifest_text = None;
    let mut active_base = String::new();
    let mut last_err = String::new();

    for branch in branches {
        let base = format!("https://raw.githubusercontent.com/{owner}/{repo}/{branch}");
        let url = format!("{base}/rusty-patches.json");
        match fetch_text(&url) {
            Ok(text) => {
                manifest_text = Some(text);
                active_base = base;
                break;
            }
            Err(e) => last_err = e,
        }
    }

    let text = manifest_text.ok_or_else(|| {
        format!(
            "Geen rusty-patches.json gevonden in {owner}/{repo} ({last_err})"
        )
    })?;

    let manifest: GitHubManifest = serde_json::from_str(&text)
        .map_err(|e| format!("Ongeldig rusty-patches.json in {owner}/{repo}: {e}"))?;

    let source_label = format!("github:{owner}/{repo}");
    let patches = manifest
        .patches
        .into_iter()
        .map(|entry| Patch {
            id: format!("{owner}/{repo}/{}", entry.id),
            name: entry.name,
            description: entry.description,
            author: if entry.author.is_empty() {
                owner.clone()
            } else {
                entry.author
            },
            version: entry.version,
            source: source_label.clone(),
            category: "universeel".to_string(),
            enabled: true,
            matches: entry.matches,
            js: resolve_optional_asset(&active_base, entry.js),
            css: resolve_optional_asset(&active_base, entry.css),
            topbar_css: resolve_optional_asset(&active_base, entry.topbar_css),
            network: entry.network,
        })
        .collect();

    Ok(patches)
}
