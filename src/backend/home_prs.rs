use super::{gh, repo_name, str_field, Result};
use serde_json::Value;
use std::{env, path::Path};

#[derive(Debug, Default, PartialEq, Eq, serde::Serialize)]
pub struct HomePullRequest {
    pub number: u64,
    pub title: String,
    pub author: String,
    pub description: String,
    pub branch: String,
    pub base: String,
    pub created_at: String,
    pub requested_at: Option<String>,
    pub stack: Option<HomeStackEntry>,
    pub review_status: String,
    #[serde(skip)]
    pub(super) node_id: String,
}

#[derive(Clone, Debug, PartialEq, Eq, serde::Serialize, serde::Deserialize)]
pub struct HomeStackEntry {
    pub number: u64,
    pub position: u64,
    pub size: u64,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub enum HomePullRequestError {
    SignInRequired,
    CliUnavailable,
    Load(String),
}

impl From<String> for HomePullRequestError {
    fn from(error: String) -> Self {
        if error.starts_with("Could not start gh:") {
            Self::CliUnavailable
        } else if error.starts_with("To get started with GitHub CLI")
            || error.contains("(HTTP 401)")
        {
            Self::SignInRequired
        } else {
            Self::Load(error)
        }
    }
}

pub fn home_pull_requests(
    author: Option<&str>,
    preview: impl FnOnce(Vec<HomePullRequest>),
) -> std::result::Result<Vec<HomePullRequest>, HomePullRequestError> {
    load_home_pull_requests(author, preview).map_err(HomePullRequestError::from)
}

pub fn valid_author(author: &str) -> bool {
    !author.is_empty()
        && author
            .bytes()
            .all(|c| c.is_ascii_alphanumeric() || matches!(c, b'-' | b'_'))
}

fn load_home_pull_requests(
    author: Option<&str>,
    preview: impl FnOnce(Vec<HomePullRequest>),
) -> Result<Vec<HomePullRequest>> {
    let mut preview = Some(preview);
    // Explicit API endpoints let Home work before the review clone exists.
    let cwd = env::current_dir().map_err(|e| e.to_string())?;
    let repo = repo_name();
    let mut items = Vec::new();
    let queries = match author {
        Some(author) if valid_author(author) => {
            vec![format!("author:{author}")]
        }
        Some(_) => return Err("Enter a GitHub username.".into()),
        None => [
            "user-review-requested:@me",
            "author:@me",
            "assignee:@me",
            "reviewed-by:@me",
        ]
        .into_iter()
        .map(str::to_owned)
        .collect(),
    };
    for qualifier in queries {
        let state = if author.is_none() { "is:open " } else { "" };
        let query = format!("q=repo:{repo} is:pr {state}{qualifier}");
        let args = [
            "-X",
            "GET",
            "search/issues",
            "-f",
            &query,
            "-F",
            "per_page=100",
        ];
        let page = gh(&cwd, &[&["api"][..], &args].concat(), None)?;
        let total = page["total_count"]
            .as_u64()
            .ok_or("Missing pull request count")?;
        if total > 0 && !search_items(&page)?.is_empty() {
            if let Some(send) = preview.take() {
                send(unique_home_pull_requests(search_items(&page)?.iter())?);
            }
        }
        // GitHub Search only exposes the first 1,000 matches per query.
        if total > 1000 || page["incomplete_results"] == true {
            return scan_home_pull_requests(&cwd, &repo, author);
        }
        if total <= 100 {
            items.extend(search_items(&page)?.iter().cloned());
        } else {
            let pages = gh(
                &cwd,
                &[&["api", "--paginate", "--slurp"][..], &args].concat(),
                None,
            )?;
            for page in pages
                .as_array()
                .ok_or("Expected pull request search pages")?
            {
                if page["total_count"]
                    .as_u64()
                    .is_some_and(|count| count > 1000)
                    || page["incomplete_results"] == true
                {
                    return scan_home_pull_requests(&cwd, &repo, author);
                }
                items.extend(search_items(page)?.iter().cloned());
            }
        }
    }
    items.sort_by(|left, right| {
        right["updated_at"]
            .as_str()
            .cmp(&left["updated_at"].as_str())
            .then_with(|| right["number"].as_u64().cmp(&left["number"].as_u64()))
    });
    let mut prs = unique_home_pull_requests(items.iter())?;
    complete_inbox(&cwd, &mut prs, author)?;
    Ok(prs)
}

fn home_pull_request_details(cwd: &Path, ids: &[&str], before: Option<&str>) -> Result<Value> {
    const QUERY: &str = "query=query($ids: [ID!]!, $before: String) {
        viewer { id }
        nodes(ids: $ids) {
            ... on PullRequest {
                number title body author { login } createdAt headRefName baseRefName state reviewDecision headRefOid isDraft
                latestOpinionatedReviews(first: 50) { nodes { viewerDidAuthor state commit { oid } } }
                stack { number size }
                stackEntry { position }
                timelineItems(last: 50, before: $before, itemTypes: [REVIEW_REQUESTED_EVENT]) {
                    pageInfo { hasPreviousPage startCursor }
                    nodes { ... on ReviewRequestedEvent { createdAt requestedReviewer { ... on User { id } } } }
                }
            }
        }
    }";
    let fields: Vec<_> = ids.iter().map(|id| format!("ids[]={id}")).collect();
    let mut args = vec!["api", "graphql", "-f", QUERY];
    for field in &fields {
        args.extend(["-F", field.as_str()]);
    }
    let before = before.map(|cursor| format!("before={cursor}"));
    if let Some(before) = &before {
        args.extend(["-f", before.as_str()]);
    }
    gh(cwd, &args, None)
}

fn enrich_home_pull_requests(cwd: &Path, prs: &mut [HomePullRequest]) -> Result<String> {
    let mut viewer_id = String::new();
    for batch in prs.chunks_mut(50) {
        let ids: Vec<_> = batch
            .iter()
            .map(|pr| pr.node_id.as_str())
            .filter(|id| !id.is_empty())
            .collect();
        if ids.is_empty() {
            continue;
        }
        let result = home_pull_request_details(cwd, &ids, None)?;
        let viewer = result["data"]["viewer"]["id"]
            .as_str()
            .ok_or("Missing GitHub viewer")?;
        viewer_id = viewer.to_owned();
        let nodes = result["data"]["nodes"]
            .as_array()
            .ok_or("Missing pull request details")?;
        for pr in batch {
            let Some(node) = nodes
                .iter()
                .find(|node| node["number"].as_u64() == Some(pr.number))
            else {
                continue;
            };
            pr.branch = str_field(node, "headRefName").into();
            pr.base = str_field(node, "baseRefName").into();
            if pr.title.is_empty() {
                pr.title = str_field(node, "title").into();
                pr.description = str_field(node, "body").into();
                pr.author = str_field(&node["author"], "login").into();
                pr.created_at = str_field(node, "createdAt").into();
            }
            pr.stack = home_stack_entry(node).or_else(|| pr.stack.take());
            pr.review_status = review_status(node).into();
            let mut timeline = node["timelineItems"].clone();
            loop {
                pr.requested_at = latest_review_request(&timeline, viewer).map(str::to_owned);
                if pr.requested_at.is_some() || timeline["pageInfo"]["hasPreviousPage"] != true {
                    break;
                }
                let cursor = timeline["pageInfo"]["startCursor"]
                    .as_str()
                    .ok_or("Missing review request pagination cursor")?;
                let older = home_pull_request_details(cwd, &[&pr.node_id], Some(cursor))?;
                timeline = older["data"]["nodes"][0]["timelineItems"].clone();
            }
        }
    }
    Ok(viewer_id)
}

fn latest_review_request<'a>(timeline: &'a Value, viewer: &str) -> Option<&'a str> {
    timeline["nodes"]
        .as_array()?
        .iter()
        .filter(|event| event["requestedReviewer"]["id"] == viewer)
        .filter_map(|event| event["createdAt"].as_str())
        .max()
}

fn home_stack_entry(node: &Value) -> Option<HomeStackEntry> {
    let number = node["stack"]["number"].as_u64()?;
    let size = node["stack"]["size"].as_u64()?;
    let position = node["stackEntry"]["position"].as_u64()?;
    (1..=size).contains(&position).then_some(HomeStackEntry {
        number,
        position,
        size,
    })
}

fn search_items(page: &Value) -> Result<&[Value]> {
    page["items"]
        .as_array()
        .map(Vec::as_slice)
        .ok_or("Expected pull request search results".into())
}

fn scan_home_pull_requests(
    cwd: &Path,
    repo: &str,
    author: Option<&str>,
) -> Result<Vec<HomePullRequest>> {
    let state = if author.is_none() { "open" } else { "all" };
    let endpoint = format!("repos/{repo}/pulls?state={state}&sort=updated&direction=desc&per_page=100");
    let pages = gh(cwd, &["api", "--paginate", "--slurp", &endpoint], None)?;
    let mut prs = matching_pull_requests_by(&pages, |pr| {
        author.is_none_or(|name| str_field(&pr["user"], "login").eq_ignore_ascii_case(name))
    })?;
    if author.is_none() {
        let user = gh(cwd, &["api", "user"], None)?;
        let login = user["login"].as_str().ok_or("Missing GitHub login")?;
        let related = matching_pull_requests(&pages, login)?;
        let viewer = enrich_home_pull_requests(cwd, &mut prs)?;
        prs.retain(|pr| {
            related.iter().any(|r| r.number == pr.number)
                || pr.review_status.starts_with("You ")
                || pr.review_status.starts_with("New commits")
        });
        expand_stacks(cwd, &mut prs, viewer)?;
    } else {
        complete_inbox(cwd, &mut prs, author)?;
    }
    Ok(prs)
}

fn matching_pull_requests(pages: &Value, login: &str) -> Result<Vec<HomePullRequest>> {
    let is_viewer = |user: &Value| {
        user["login"]
            .as_str()
            .is_some_and(|name| name.eq_ignore_ascii_case(login))
    };
    matching_pull_requests_by(pages, |pr| {
        is_viewer(&pr["user"])
            || ["assignees", "requested_reviewers"].iter().any(|field| {
                pr[*field]
                    .as_array()
                    .is_some_and(|users| users.iter().any(is_viewer))
            })
    })
}

fn matching_pull_requests_by(
    pages: &Value,
    matches: impl Fn(&Value) -> bool,
) -> Result<Vec<HomePullRequest>> {
    let pages = pages
        .as_array()
        .ok_or("Expected pull request pages")?
        .iter()
        .map(|page| page.as_array().ok_or("Expected a pull request list"))
        .collect::<std::result::Result<Vec<_>, _>>()?;
    unique_home_pull_requests(pages.into_iter().flatten().filter(|pr| matches(pr)))
}

fn unique_home_pull_requests<'a>(
    items: impl IntoIterator<Item = &'a Value>,
) -> Result<Vec<HomePullRequest>> {
    let mut seen = std::collections::HashSet::new();
    let mut result = Vec::new();
    for pr in items {
        let number = pr["number"].as_u64().ok_or("Missing PR number")?;
        if seen.insert(number) {
            result.push(HomePullRequest {
                number,
                title: pr["title"].as_str().ok_or("Missing PR title")?.into(),
                author: pr["user"]["login"]
                    .as_str()
                    .unwrap_or("Unknown author")
                    .into(),
                description: str_field(pr, "body").into(),
                branch: str_field(&pr["head"], "ref").into(),
                base: str_field(&pr["base"], "ref").into(),
                created_at: str_field(pr, "created_at").into(),
                node_id: str_field(pr, "node_id").into(),
                ..HomePullRequest::default()
            });
        }
    }
    Ok(result)
}

fn review_status(node: &Value) -> &'static str {
    match node["state"].as_str() {
        Some("MERGED") => return "Merged",
        Some("CLOSED") => return "Closed",
        _ => {}
    }
    if let Some(review) = node["latestOpinionatedReviews"]["nodes"]
        .as_array()
        .and_then(|rows| rows.iter().find(|row| row["viewerDidAuthor"] == true))
    {
        match review["state"].as_str() {
            Some("APPROVED")
                if review["commit"]["oid"].is_string()
                    && node["headRefOid"].is_string()
                    && review["commit"]["oid"] != node["headRefOid"] =>
            {
                return "New commits since approval"
            }
            Some("APPROVED") => return "You approved",
            Some("CHANGES_REQUESTED") => return "You requested changes",
            _ => {}
        }
    }
    match node["reviewDecision"].as_str() {
        Some("APPROVED") => "Approved",
        Some("CHANGES_REQUESTED") => "Changes requested",
        _ if node["isDraft"] == true => "Draft",
        _ if node["reviewDecision"] == "REVIEW_REQUIRED" => "Review required",
        _ => "Open",
    }
}

fn complete_inbox(cwd: &Path, prs: &mut Vec<HomePullRequest>, author: Option<&str>) -> Result<()> {
    let viewer = enrich_home_pull_requests(cwd, prs)?;
    if author.is_none() {
        expand_stacks(cwd, prs, viewer)?;
    }
    Ok(())
}

// Membership survives a merged or dismissed review disappearing from search.
// Only persist identities and ordering. Obtain fresh content and state from GitHub.
type TrackedMember = (u64, String, HomeStackEntry);

fn expand_stacks(cwd: &Path, prs: &mut Vec<HomePullRequest>, mut viewer: String) -> Result<()> {
    use sha2::{Digest, Sha256};
    let dir = super::state_dir().join("active-stacks");
    if viewer.is_empty() {
        if !dir.exists() {
            return Ok(());
        }
        let result = gh(cwd, &["api", "graphql", "-f", "query={viewer{id}}"], None)?;
        viewer = result["data"]["viewer"]["id"]
            .as_str()
            .ok_or("Missing GitHub viewer")?
            .into();
    }
    let path = dir.join(format!("{:x}.json", Sha256::digest(viewer.as_bytes())));
    let saved: Vec<TrackedMember> = std::fs::read(&path)
        .ok()
        .and_then(|b| serde_json::from_slice(&b).ok())
        .unwrap_or_default();
    let mut missing: Vec<_> = saved
        .into_iter()
        .filter(|(number, _, _)| !prs.iter().any(|pr| pr.number == *number))
        .map(|(number, node_id, stack)| HomePullRequest {
            number,
            node_id,
            stack: Some(stack),
            ..Default::default()
        })
        .collect();
    if !missing.is_empty() {
        let current = enrich_home_pull_requests(cwd, &mut missing)?;
        if current != viewer {
            return Err("GitHub account changed during refresh.".into());
        }
        prs.extend(
            missing
                .into_iter()
                .filter(|pr| !pr.review_status.is_empty()),
        );
    }
    fetch_missing_members(cwd, prs)?;
    let tracked: Vec<_> = prs
        .iter()
        .filter_map(|pr| Some((pr.number, &pr.node_id, pr.stack.as_ref()?)))
        .collect();
    if !tracked.is_empty() || path.exists() {
        let persist = || -> std::io::Result<()> {
            std::fs::create_dir_all(&dir)?;
            let mut pending = tempfile::NamedTempFile::new_in(&dir)?;
            serde_json::to_writer(&mut pending, &tracked)?;
            pending.persist(&path)?;
            Ok(())
        };
        if let Err(error) = persist() {
            eprintln!("Could not remember stack membership: {error}");
        }
    }
    Ok(())
}

fn fetch_missing_members(cwd: &Path, prs: &mut Vec<HomePullRequest>) -> Result<()> {
    use std::collections::{HashMap, HashSet};
    let mut groups = HashMap::new();
    for pr in prs.iter() {
        if let Some(stack) = &pr.stack {
            let group = groups
                .entry(stack.number)
                .or_insert((0, stack.size, pr.node_id.clone()));
            group.0 += 1;
        }
    }
    let mut seen: HashSet<_> = prs.iter().map(|pr| pr.number).collect();
    let mut extra = Vec::new();
    for (_, (count, size, id)) in groups {
        if count >= size {
            continue;
        }
        let query = "query=query($id:ID!, $after:String) {
            node(id:$id) { ... on PullRequest { stack { entries(first:100, after:$after) {
                pageInfo { hasNextPage endCursor }
                nodes { position pullRequest { id number title body author { login } createdAt } }
            } } } }
        }";
        let id = format!("id={id}");
        let mut after = None;
        loop {
            let mut args = vec!["api", "graphql", "-f", query, "-f", &id];
            if let Some(cursor) = after.as_deref() {
                args.extend(["-f", cursor]);
            }
            let response = gh(cwd, &args, None)?;
            let entries = &response["data"]["node"]["stack"]["entries"];
            for member in entries["nodes"].as_array().into_iter().flatten() {
                let pr = &member["pullRequest"];
                let Some(number) = pr["number"].as_u64() else {
                    continue;
                };
                if seen.insert(number) {
                    extra.push(HomePullRequest {
                        number,
                        node_id: str_field(pr, "id").into(),
                        title: str_field(pr, "title").into(),
                        author: str_field(&pr["author"], "login").into(),
                        description: str_field(pr, "body").into(),
                        created_at: str_field(pr, "createdAt").into(),
                        ..Default::default()
                    });
                }
            }
            if entries["pageInfo"]["hasNextPage"] != true {
                break;
            }
            let cursor = entries["pageInfo"]["endCursor"]
                .as_str()
                .ok_or("Missing stack cursor")?;
            after = Some(format!("after={cursor}"));
        }
    }
    enrich_home_pull_requests(cwd, &mut extra)?;
    prs.extend(extra);
    let active: HashSet<_> = prs
        .iter()
        .filter(|pr| pr.review_status != "Merged")
        .filter_map(|pr| pr.stack.as_ref().map(|s| s.number))
        .collect();
    prs.retain(|pr| {
        pr.review_status != "Merged"
            || pr
                .stack
                .as_ref()
                .is_some_and(|s| active.contains(&s.number))
    });
    Ok(())
}
