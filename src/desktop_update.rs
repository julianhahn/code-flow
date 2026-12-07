use anyhow::{anyhow, bail, ensure, Context, Result};
use fs2::FileExt;
use serde::Serialize;
use serde_json::Value;
use sha2::{Digest, Sha256};
use std::{
    fs::{self, File},
    io,
    path::{Path, PathBuf},
    process::{Command, Stdio},
    time::{Duration, Instant},
};

const REPO: &str = "julianhahn/code-flow";
const LATEST: &str = "https://api.github.com/repos/julianhahn/code-flow/releases/latest";
const MAX_ARCHIVE: u64 = 256 * 1024 * 1024;
const MARKER: &str = "desktop-install";

#[cfg(target_os = "linux")]
const PACKAGE: (&str, &[(&str, &str)], &str) = (
    "code-flow-linux-x64.tar.gz",
    &[("code-flow", "code-flow")],
    "code-flow",
);
#[cfg(target_os = "macos")]
const PACKAGE: (&str, &[(&str, &str)], &str) = (
    "code-flow-macos-arm64.tar.gz",
    &[
        ("code-flow", "code-flow-native"),
        ("code-flow-appkit", "code-flow-appkit"),
    ],
    "code-flow",
);
#[cfg(windows)]
const PACKAGE: (&str, &[(&str, &str)], &str) = (
    "code-flow-windows-x64.zip",
    &[
        ("code-flow.exe", "code-flow.exe"),
        ("code-flow-winforms.exe", "code-flow-winforms.exe"),
        ("code-flow-map.dll", "code-flow-map.dll"),
    ],
    "code-flow-winforms.exe",
);

#[derive(Debug, Serialize)]
pub struct Update {
    pub version: String,
    #[serde(skip)]
    hash: String,
    #[serde(skip)]
    size: u64,
}

fn version(text: &str) -> Option<[u64; 3]> {
    let parts: Vec<_> = text
        .split('.')
        .map(|part| {
            let number: u64 = part.parse().ok()?;
            (number.to_string() == part).then_some(number)
        })
        .collect::<Option<_>>()?;
    parts.try_into().ok()
}

fn find_update(release: &Value, current: [u64; 3], asset: &str) -> Option<Update> {
    if release["draft"].as_bool()? || release["prerelease"].as_bool()? {
        return None;
    }
    let published = release["tag_name"].as_str()?.strip_prefix('v')?;
    if version(published)? <= current {
        return None;
    }
    let asset = release["assets"]
        .as_array()?
        .iter()
        .find(|item| item["name"] == asset)?;
    let hash = asset["digest"].as_str()?.strip_prefix("sha256:")?;
    let size = asset["size"].as_u64()?;
    (hash.len() == 64
        && hash.bytes().all(|b| b.is_ascii_hexdigit())
        && (1..=MAX_ARCHIVE).contains(&size))
    .then(|| Update {
        version: published.into(),
        hash: hash.to_ascii_lowercase(),
        size,
    })
}

fn install_dir() -> Result<PathBuf> {
    let exe = std::env::current_exe()?;
    let dir = exe
        .parent()
        .ok_or_else(|| anyhow!("Missing application directory."))?;
    ensure!(
        dir.join(MARKER).is_file(),
        "This copy was started outside an update-enabled installation."
    );
    Ok(dir.into())
}

fn supported() -> bool {
    cfg!(any(
        all(target_os = "linux", target_arch = "x86_64"),
        all(target_os = "macos", target_arch = "aarch64"),
        all(windows, target_arch = "x86_64")
    ))
}

fn lock(dir: &Path) -> io::Result<File> {
    File::options()
        .read(true)
        .write(true)
        .create(true)
        .truncate(false)
        .open(dir.join("update.lock"))
}

pub fn hold_installation() -> Result<Option<File>> {
    let Ok(dir) = install_dir() else {
        return Ok(None);
    };
    let lock = lock(&dir)?;
    FileExt::try_lock_shared(&lock)
        .context("Code Flow is installing an update. Open it again in a moment.")?;
    Ok(Some(lock))
}

fn command(program: impl AsRef<std::ffi::OsStr>) -> Command {
    let mut command = Command::new(program);
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        command.creation_flags(0x08000000);
    }
    command.stdin(Stdio::null());
    command
}

pub fn check() -> Result<Option<Update>> {
    if !supported() || install_dir().is_err() {
        return Ok(None);
    }
    let output = command("curl")
        .args([
            "--silent",
            "--show-error",
            "--fail",
            "--max-time",
            "10",
            "--max-filesize",
            "1048576",
            "--proto",
            "=https",
            LATEST,
        ])
        .output()?;
    if !output.status.success() {
        return Ok(None);
    }
    Ok(find_update(
        &serde_json::from_slice(&output.stdout)?,
        version(env!("CARGO_PKG_VERSION")).context("Invalid installed version")?,
        PACKAGE.0,
    ))
}

pub fn stage(wanted: &str) -> Result<()> {
    let dir = install_dir()?;
    let update = check()?
        .filter(|update| update.version == wanted)
        .context("The available version changed. Restart Code Flow to check again.")?;
    let stage = tempfile::Builder::new()
        .prefix(".update-")
        .tempdir_in(&dir)?;
    let archive = stage.path().join(PACKAGE.0);
    let tag = format!("v{}", update.version);
    let url = format!(
        "https://github.com/{REPO}/releases/download/{tag}/{}",
        PACKAGE.0
    );
    let status = command("curl")
        .args([
            "--silent",
            "--show-error",
            "--fail",
            "--location",
            "--max-time",
            "120",
            "--proto",
            "=https",
            "--proto-redir",
            "=https",
            "--max-filesize",
        ])
        .arg(update.size.to_string())
        .arg("--output")
        .arg(&archive)
        .arg(url)
        .status()?;
    ensure!(status.success(), "The update could not be downloaded.");
    let mut file = File::open(&archive)?;
    ensure!(
        file.metadata()?.len() == update.size,
        "The update download is incomplete."
    );
    let mut hash = Sha256::new();
    io::copy(&mut file, &mut hash)?;
    ensure!(
        format!("{:x}", hash.finalize()) == update.hash,
        "The update checksum did not match."
    );
    let status = command("gh")
        .args(["attestation", "verify"])
        .arg(&archive)
        .args([
            "--repo",
            &format!("github.com/{REPO}"),
            "--signer-workflow",
            &format!("{REPO}/.github/workflows/desktop.yml"),
            "--source-ref",
            &format!("refs/tags/{tag}"),
            "--deny-self-hosted-runners",
        ])
        .output()
        .context("GitHub CLI is required to verify the update.")?;
    ensure!(
        status.status.success(),
        "Could not verify the Code Flow release signature. Check GitHub CLI access."
    );
    drop(file);
    for &(member, target) in PACKAGE.1 {
        extract(&archive, member, &stage.path().join(target))?;
    }
    fs::remove_file(archive)?;
    let helper = stage
        .path()
        .join(if cfg!(windows) { "apply.exe" } else { "apply" });
    fs::copy(std::env::current_exe()?, &helper)?;
    let log = File::create(dir.join("update.log"))?;
    command(&helper)
        .arg("--desktop-apply-update")
        .stdout(log.try_clone()?)
        .stderr(log)
        .spawn()?;
    let _ = stage.keep();
    Ok(())
}

fn extract(archive: &Path, member: &str, target: &Path) -> Result<()> {
    #[cfg(windows)]
    let tar = PathBuf::from(std::env::var_os("SystemRoot").context("Missing Windows system path")?)
        .join("System32/tar.exe");
    #[cfg(not(windows))]
    let tar = "tar";
    let out = File::create(target)?;
    let status = command(tar)
        .arg("-xOf")
        .arg(archive)
        .arg(format!("./payload/{member}"))
        .stdout(out)
        .status()?;
    ensure!(
        status.success() && target.metadata()?.len() > 0,
        "Missing update component {member}."
    );
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        fs::set_permissions(target, fs::Permissions::from_mode(0o755))?;
    }
    Ok(())
}

/// The helper runs from the staged copy so Windows can replace the installed executable.
pub fn apply() -> Result<()> {
    let exe = std::env::current_exe()?;
    let stage = exe.parent().context("Missing staging directory.")?;
    let dir = stage.parent().context("Missing installation directory.")?;
    ensure!(
        stage
            .file_name()
            .and_then(|name| name.to_str())
            .is_some_and(|name| name.starts_with(".update-"))
            && dir.join(MARKER).is_file(),
        "Invalid update directory."
    );
    let lock = lock(dir)?;
    let start = Instant::now();
    loop {
        match FileExt::try_lock_exclusive(&lock) {
            Ok(()) => break,
            Err(error) if error.kind() == fs2::lock_contended_error().kind() => {
                if start.elapsed() >= Duration::from_secs(30) {
                    bail!("Close all Code Flow windows before installing the update.");
                }
                std::thread::sleep(Duration::from_millis(100));
            }
            Err(error) => return Err(error.into()),
        }
    }
    let backup = tempfile::tempdir_in(dir)?;
    let mut changed = Vec::new();
    let result = (|| -> Result<()> {
        for &(_, name) in PACKAGE.1 {
            let target = dir.join(name);
            let previous = backup.path().join(name);
            if target.is_file() {
                fs::rename(&target, &previous)?;
            }
            changed.push((target.clone(), previous));
            fs::rename(stage.join(name), target)?;
        }
        Ok(())
    })();
    if let Err(error) = result {
        for (target, previous) in changed.iter().rev() {
            if target.is_file() {
                fs::remove_file(target)?;
            }
            if previous.is_file() {
                if let Err(rollback) = fs::rename(previous, target) {
                    let saved = backup.keep();
                    return Err(rollback).context(format!(
                        "Update rollback needs files in {}",
                        saved.display()
                    ));
                }
            }
        }
        return Err(error);
    }
    drop(lock);
    #[cfg(target_os = "macos")]
    let mut restart = {
        let mut open = command("open");
        open.arg("-n").arg(
            dir.parent()
                .and_then(Path::parent)
                .context("Missing app bundle")?,
        );
        open
    };
    #[cfg(not(target_os = "macos"))]
    let mut restart = command(dir.join(PACKAGE.2));
    restart
        .stdout(Stdio::null())
        .stderr(Stdio::null())
        .spawn()?;
    #[cfg(unix)]
    fs::remove_dir_all(stage)?;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn only_a_newer_stable_release_with_an_exact_verified_asset_qualifies() {
        let mut release = json!({
            "tag_name": "v0.10.0", "draft": false, "prerelease": false,
            "assets": [{"name": "desktop.zip", "digest": format!("sha256:{}", "a".repeat(64)), "size": 20}]
        });
        assert_eq!(
            find_update(&release, [0, 9, 0], "desktop.zip")
                .unwrap()
                .version,
            "0.10.0"
        );
        assert!(find_update(&release, [0, 10, 0], "desktop.zip").is_none());
        assert!(find_update(&release, [0, 9, 0], "other.zip").is_none());
        release["prerelease"] = json!(true);
        assert!(find_update(&release, [0, 9, 0], "desktop.zip").is_none());
        release["prerelease"] = json!(false);
        release["assets"][0]["digest"] = json!("sha256:bad");
        assert!(find_update(&release, [0, 9, 0], "desktop.zip").is_none());
    }
}
