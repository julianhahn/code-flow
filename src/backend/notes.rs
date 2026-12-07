//! Local notes storage and optimistic concurrency shared by desktop clients.
use super::{database, Result};
use rusqlite::{params, OptionalExtension};

pub(crate) type Spans = Vec<(String, i32, i32)>;

fn note_version(body: &str, spans: &Spans) -> Result<String> {
    use sha2::{Digest, Sha256};
    let bytes = serde_json::to_vec(&(body, spans)).map_err(|error| error.to_string())?;
    Ok(format!("{:x}", Sha256::digest(bytes)))
}

pub(crate) fn review_note(number: u64) -> Result<serde_json::Value> {
    let (body, spans) = read_note(&notes_db()?, number)?;
    let version = note_version(&body, &spans)?;
    Ok(serde_json::json!({"text": body, "spans": spans, "version": version}))
}

pub(crate) fn update_review_note(
    number: u64,
    body: &str,
    mut spans: Spans,
    expected: &str,
) -> Result<String> {
    let size = body.chars().count();
    if spans.iter().any(|(tag, start, end)| {
        !matches!(tag.as_str(), "bold" | "italic" | "underline")
            || *start < 0
            || *start >= *end
            || *end as usize > size
    }) {
        return Err("Invalid review note formatting.".into());
    }
    spans.sort_unstable();
    let mut db = notes_db()?;
    let tx = db
        .transaction_with_behavior(rusqlite::TransactionBehavior::Immediate)
        .map_err(|error| error.to_string())?;
    let (previous, formatting) = read_note(&tx, number)?;
    if note_version(&previous, &formatting)? != expected {
        return Err(
            "This note changed in another window. Copy your changes before reopening it.".into(),
        );
    }
    save_note(&tx, number, body, &spans)?;
    tx.commit().map_err(|error| error.to_string())?;
    note_version(body, &spans)
}

pub(crate) fn notes_db() -> Result<rusqlite::Connection> {
    prepare_notes_db(database("notes.sqlite3")?)
}

fn prepare_notes_db(mut db: rusqlite::Connection) -> Result<rusqlite::Connection> {
    let tx = db
        .transaction_with_behavior(rusqlite::TransactionBehavior::Immediate)
        .map_err(|e| e.to_string())?;
    tx.execute_batch("CREATE TABLE IF NOT EXISTS notes(pr INTEGER PRIMARY KEY,body TEXT NOT NULL,formatting TEXT NOT NULL DEFAULT '[]')").map_err(|e|e.to_string())?;
    let exists: bool = tx
        .query_row(
            "SELECT EXISTS(SELECT 1 FROM pragma_table_info('notes') WHERE name='formatting')",
            [],
            |row| row.get(0),
        )
        .map_err(|e| e.to_string())?;
    if !exists {
        tx.execute_batch("ALTER TABLE notes ADD COLUMN formatting TEXT NOT NULL DEFAULT '[]'")
            .map_err(|e| e.to_string())?;
    }
    tx.commit().map_err(|e| e.to_string())?;
    Ok(db)
}

pub(crate) fn read_note(db: &rusqlite::Connection, number: u64) -> Result<(String, Spans)> {
    let row = db
        .query_row(
            "SELECT body,formatting FROM notes WHERE pr=?",
            [number],
            |r| Ok((r.get::<_, String>(0)?, r.get::<_, String>(1)?)),
        )
        .optional()
        .map_err(|e| e.to_string())?;
    let Some((body, formatting)) = row else {
        return Ok((String::new(), Vec::new()));
    };
    let spans =
        serde_json::from_str(&formatting).map_err(|e| format!("Invalid note formatting: {e}"))?;
    Ok((body, spans))
}

pub(crate) fn save_note(db: &rusqlite::Connection, number: u64, body: &str, spans: &Spans) -> Result<()> {
    let serialized = serde_json::to_string(spans).map_err(|e| e.to_string())?;
    db.execute(
        "INSERT OR REPLACE INTO notes(pr,body,formatting) VALUES(?,?,?)",
        params![number, body, serialized],
    )
    .map_err(|e| e.to_string())?;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn old_notes_and_overlapping_character_spans_survive_a_restart() {
        let temp = tempfile::tempdir().unwrap();
        let file = temp.path().join("notes.sqlite3");
        let old = rusqlite::Connection::open(&file).unwrap();
        old.execute_batch("CREATE TABLE notes(pr INTEGER PRIMARY KEY,body TEXT NOT NULL); INSERT INTO notes VALUES(2,'legacy')").unwrap();
        let db = prepare_notes_db(old).unwrap();
        assert_eq!(read_note(&db, 2).unwrap(), ("legacy".into(), Vec::new()));
        let spans = vec![
            ("bold".into(), 0, 2),
            ("italic".into(), 1, 3),
            ("underline".into(), 3, 4),
        ];
        save_note(&db, 7, "猫😀ab", &spans).unwrap();
        drop(db);
        let reopened = prepare_notes_db(rusqlite::Connection::open(&file).unwrap()).unwrap();
        assert_eq!(read_note(&reopened, 7).unwrap(), ("猫😀ab".into(), spans));
        assert_eq!(read_note(&reopened, 2).unwrap().0, "legacy");
        assert_eq!(read_note(&reopened, 10).unwrap().0, "");
    }
}
