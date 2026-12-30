use std::collections::HashSet;

/// Compacte, supersnelle Rust adblock-engine die uBlock Origin / EasyList filter-syntax ondersteunt:
/// - `||domein.tld^` (domein + subdomeinen blokkeren)
/// - `@@||domein.tld^` (uitzondering / allowlist)
/// - `substrings` (URL-patroon blokkeren)
/// - `##selector` (cosmetische CSS om lege advertentieblokken te verbergen)
#[derive(Debug, Clone)]
pub struct RustyAdblockEngine {
    blocked_domains: HashSet<String>,
    allowed_domains: HashSet<String>,
    url_substrings: Vec<String>,
    cosmetic_selectors: Vec<String>,
}

impl RustyAdblockEngine {
    pub fn from_filter_list(list: &str) -> Self {
        let mut engine = Self {
            blocked_domains: HashSet::new(),
            allowed_domains: HashSet::new(),
            url_substrings: Vec::new(),
            cosmetic_selectors: Vec::new(),
        };
        engine.add_rules(list);
        engine
    }

    pub fn builtin() -> Self {
        Self::from_filter_list(BUILTIN_EASYLIST_SUBSET)
    }

    pub fn add_rules(&mut self, list: &str) {
        for raw_line in list.lines() {
            let line = raw_line.trim();
            if line.is_empty() || line.starts_with('!') || line.starts_with('[') {
                continue;
            }
            if let Some(selector) = line.strip_prefix("##") {
                let s = selector.trim();
                if !s.is_empty() {
                    self.cosmetic_selectors.push(s.to_string());
                }
                continue;
            }
            if let Some(allow) = line.strip_prefix("@@||") {
                let domain = allow.split('^').next().unwrap_or(allow).split('/').next().unwrap_or("").trim().to_lowercase();
                if !domain.is_empty() {
                    self.allowed_domains.insert(domain);
                }
                continue;
            }
            if let Some(block) = line.strip_prefix("||") {
                let cleaned = block.split('^').next().unwrap_or(block).trim().to_lowercase();
                if !cleaned.is_empty() && !cleaned.contains('/') && !cleaned.contains('*') {
                    self.blocked_domains.insert(cleaned);
                } else if !cleaned.is_empty() {
                    self.url_substrings.push(cleaned.replace('*', ""));
                }
                continue;
            }
            if !line.contains("##") {
                let pattern = line.trim_matches('*').to_lowercase();
                if pattern.len() >= 4 {
                    self.url_substrings.push(pattern);
                }
            }
        }
    }

    fn extract_host(url: &str) -> Option<&str> {
        let rest = url
            .strip_prefix("https://")
            .or_else(|| url.strip_prefix("http://"))?;
        let end = rest.find(['/', '?', '#', ':']).unwrap_or(rest.len());
        Some(&rest[..end])
    }

    fn matches_domain_set(set: &HashSet<String>, host: &str) -> bool {
        let mut current = host;
        loop {
            if set.contains(current) {
                return true;
            }
            match current.find('.') {
                Some(idx) => current = &current[idx + 1..],
                None => return false,
            }
        }
    }

    pub fn should_block(&self, url: &str) -> bool {
        let lower = url.to_lowercase();
        if let Some(host) = Self::extract_host(&lower) {
            if Self::matches_domain_set(&self.allowed_domains, host) {
                return false;
            }
            if Self::matches_domain_set(&self.blocked_domains, host) {
                return true;
            }
        }
        self.url_substrings.iter().any(|p| lower.contains(p))
    }

    pub fn cosmetic_css(&self) -> String {
        if self.cosmetic_selectors.is_empty() {
            return String::new();
        }
        format!(
            "{} {{ display: none !important; visibility: hidden !important; }}",
            self.cosmetic_selectors.join(", ")
        )
    }
}

/// Ingebouwde Rusty Adblock filterlijst (uBlock / EasyList / EasyPrivacy syntax).
pub const BUILTIN_EASYLIST_SUBSET: &str = r#"
! === Advertentienetwerken ===
||doubleclick.net^
||googlesyndication.com^
||googleadservices.com^
||adservice.google.com^
||adservice.google.nl^
||pagead2.googlesyndication.com^
||tpc.googlesyndication.com^
||ade.googlesyndication.com^
||partner.googleadservices.com^
||ads.youtube.com^
||ad.youtube.com^
||adnxs.com^
||advertising.com^
||adsrvr.org^
||adform.net^
||adroll.com^
||adcolony.com^
||admob.com^
||amazon-adsystem.com^
||casalemedia.com^
||criteo.com^
||criteo.net^
||outbrain.com^
||taboola.com^
||pubmatic.com^
||rubiconproject.com^
||openx.net^
||smartadserver.com^
||mediavine.com^
||media.net^
||mgid.com^
||revcontent.com^
||sharethrough.com^
||bidswitch.net^
||indexww.com^
||3lift.com^
||lijit.com^
||yieldmo.com^
||moatads.com^
||zemanta.com^
||teads.tv^
||gumgum.com^
||kargo.com^
||spotxchange.com^
||undertone.com^
||quantserve.com^
||serving-sys.com^
||flashtalking.com^
||popads.net^
||popcash.net^
||propellerads.com^
||exoclick.com^
||trafficjunky.net^
||juicyads.com^

! === Trackers & Analytics ===
||google-analytics.com^
||ssl.google-analytics.com^
||analytics.google.com^
||googletagmanager.com^
||googletagservices.com^
||connect.facebook.net^
||pixel.facebook.com^
||analytics.tiktok.com^
||ads.tiktok.com^
||bat.bing.com^
||analytics.twitter.com^
||ads-twitter.com^
||static.ads-twitter.com^
||snap.licdn.com^
||px.ads.linkedin.com^
||hotjar.com^
||static.hotjar.com^
||clarity.ms^
||mixpanel.com^
||segment.io^
||segment.com^
||amplitude.com^
||heap.io^
||fullstory.com^
||mouseflow.com^
||crazyegg.com^
||scorecardresearch.com^
||chartbeat.com^
||newrelic.com^
||nr-data.net^
||sentry.io^
||bugsnag.com^
||onetrust.com^
||cookielaw.org^
||cookiebot.com^
||consensu.org^
||quantcast.mgr.consensu.org^

! === URL patronen ===
/pagead/
/doubleclick/
/adserver/
/adservice/
/google_ads
/bannerads/
/sponsor_ads/
/prebid.js
/popunder.js

! === Cosmetische regels (lege ad-blokken verbergen) ===
##.adsbygoogle
##ins.adsbygoogle
##[id^="google_ads_iframe"]
##[id^="div-gpt-ad"]
##.ad-banner
##.ad-container
##.ad-slot
##.ad-wrapper
##.advertisement
##.sponsored-content
##ytd-ad-slot-renderer
##ytd-display-ad-renderer
##ytd-banner-promo-renderer
##.ytp-ad-overlay-container
"#;
