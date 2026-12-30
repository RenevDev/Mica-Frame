pub mod adblock;
pub mod config;
pub mod github;
pub mod packager;

pub use adblock::RustyAdblockEngine;
pub use config::{AppConfig, NetworkRule, Patch, TopbarConfig, default_user_agent, builtin_patches};
pub use github::fetch_github_patches;
pub use packager::{build_app_bundle, install_directly, save_installer, slugify};
