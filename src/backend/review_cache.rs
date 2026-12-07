use super::{Result, Review};
use serde::{de::DeserializeOwned, Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::{
    fs,
    path::{Path, PathBuf},
};

#[derive(Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub(crate) enum ViewKind {
    Diff,
    Flows,
    Overview,
    Diagrams,
}

#[derive(Serialize, Deserialize)]
pub(super) struct SavedView {
    head: String,
    base: String,
    merge: String,
    kind: ViewKind,
    bundle: Option<String>,
}

pub(super) struct Cache {
    path: PathBuf,
}

impl Cache {
    pub(super) fn new(state: &Path, scope: &str) -> Self {
        Self {
            path: state
                .join("review-cache-v1")
                .join(format!("{:x}", Sha256::digest(scope.as_bytes()))),
        }
    }

    fn read<T: DeserializeOwned>(&self, name: &str) -> Option<T> {
        serde_json::from_slice(&fs::read(self.path.join(name)).ok()?).ok()
    }

    fn write(&self, name: &str, data: &impl Serialize) -> Result<()> {
        fs::create_dir_all(&self.path).map_err(|e| e.to_string())?;
        let mut pending = tempfile::NamedTempFile::new_in(&self.path).map_err(|e| e.to_string())?;
        serde_json::to_writer(&mut pending, data).map_err(|e| e.to_string())?;
        pending
            .persist(self.path.join(name))
            .map_err(|e| e.to_string())?;
        Ok(())
    }

    pub(super) fn diff(&self, scope: &str, head: &str, base: &str, merge: &str) -> Option<Review> {
        self.read::<Review>("diff.json").filter(|saved| {
            saved.scope == scope && saved.head == head && saved.base == base && saved.merge == merge
        })
    }

    pub(super) fn latest_diff(&self, scope: &str) -> Option<Review> {
        self.read::<Review>("diff.json").filter(|saved| saved.scope == scope)
    }

    pub(super) fn save_diff(&self, review: &Review) -> Result<()> {
        self.write("diff.json", review)
    }

    pub(super) fn pr_metadata(&self) -> Option<serde_json::Value> {
        self.read("pr.json")
    }

    pub(super) fn save_pr_metadata(&self, metadata: &serde_json::Value) -> Result<()> {
        self.write("pr.json", metadata)
    }

    pub(super) fn view(&self) -> Option<SavedView> {
        self.read("view.json")
    }

    pub(super) fn save_view(
        &self,
        review: &Review,
        kind: ViewKind,
        bundle: Option<&[u8]>,
    ) -> Result<()> {
        let bundle = bundle
            .map(std::str::from_utf8)
            .transpose()
            .map_err(|e| e.to_string())?;
        self.write(
            "view.json",
            &SavedView {
                head: review.head.clone(),
                base: review.base.clone(),
                merge: review.merge.clone(),
                kind,
                bundle: bundle.map(str::to_owned),
            },
        )
    }
}

impl SavedView {
    pub(super) fn bundle(self, review: &Review, kind: Option<ViewKind>) -> Option<Option<Vec<u8>>> {
        if self.head != review.head
            || self.base != review.base
            || self.merge != review.merge
            || kind.is_some_and(|kind| self.kind != kind)
        {
            return None;
        }
        let bytes = self.bundle.map(String::into_bytes);
        if let Some(bundle) = &bytes {
            crate::canvas::validate_review(bundle, review).ok()?;
        }
        Some(bytes)
    }
}

#[test]
fn cache_requires_the_same_scope_and_comparison() {
    let dir = tempfile::tempdir().unwrap();
    let cache = Cache::new(dir.path(), "pr:42");
    let mut review = Review {
        scope: "pr:42".into(),
        head: "head".into(),
        base: "base".into(),
        merge: "merge".into(),
        files: Vec::new(),
    };
    cache.save_diff(&review).unwrap();
    cache.save_view(&review, ViewKind::Diff, None).unwrap();
    assert!(cache.diff("pr:42", "head", "base", "merge").is_some());
    assert!(cache.diff("pr:43", "head", "base", "merge").is_none());
    assert!(cache.diff("pr:42", "new", "base", "merge").is_none());
    assert_eq!(
        cache.view().unwrap().bundle(&review, Some(ViewKind::Diff)),
        Some(None)
    );
    assert_eq!(
        cache
            .view()
            .unwrap()
            .bundle(&review, Some(ViewKind::Diagrams)),
        None
    );
    review.base = "new-base".into();
    assert_eq!(cache.view().unwrap().bundle(&review, None), None);
}
