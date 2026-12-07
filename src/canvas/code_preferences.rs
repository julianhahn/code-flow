use std::{
    fs,
    io::{self, Write},
    path::Path,
};

const SETTINGS_FILE: &str = "flow-code-font-size";
pub(crate) const DEFAULT_FONT_SIZE: i32 = 13;
pub(crate) const MIN_FONT_SIZE: i32 = 8;
pub(crate) const MAX_FONT_SIZE: i32 = 24;

pub(crate) fn font_size(dir: &Path) -> i32 {
    fs::read_to_string(dir.join(SETTINGS_FILE))
        .ok()
        .and_then(|value| value.trim().parse::<i32>().ok())
        .unwrap_or(DEFAULT_FONT_SIZE)
        .clamp(MIN_FONT_SIZE, MAX_FONT_SIZE)
}

pub(crate) fn save_font_size(dir: &Path, size: i32) -> io::Result<()> {
    if !(MIN_FONT_SIZE..=MAX_FONT_SIZE).contains(&size) {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "Code font size must be from 8 to 24.",
        ));
    }
    fs::create_dir_all(dir)?;
    let mut pending = tempfile::NamedTempFile::new_in(dir)?;
    write!(pending, "{size}")?;
    pending.persist(dir.join(SETTINGS_FILE))?;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn font_size_handles_existing_preferences_and_rejects_bad_writes() {
        let root = tempfile::tempdir().unwrap();
        let dir = root.path();
        assert_eq!(font_size(dir), DEFAULT_FONT_SIZE);
        fs::write(dir.join(SETTINGS_FILE), "30\n").unwrap();
        assert_eq!(font_size(dir), MAX_FONT_SIZE);
        save_font_size(dir, 16).unwrap();
        assert!(save_font_size(dir, 7).is_err());
        assert_eq!(font_size(dir), 16);
        fs::write(dir.join(SETTINGS_FILE), "invalid").unwrap();
        assert_eq!(font_size(dir), DEFAULT_FONT_SIZE);
    }
}
