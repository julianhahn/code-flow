import * as ui from "./components.js";

export default { title: "Code Flow/Review", tags: ["visual"] };

const story = (render, dark = false, tight = false) => ({render: () => ui.scene(render(), dark, tight)});
export const Dashboard = story(ui.dashboard);
export const PullRequestOverview = story(ui.overview);
export const ReviewSource = story(ui.statusBar);
export const FlowNavigation = story(ui.flowBar);
export const ReviewProgress = story(() => ui.progress());
export const MapToolbar = story(ui.mapToolbar);
export const SelectedMapCard = story(() => ui.cardFrame(ui.mapCard(ui.card, true)), false, true);
export const ApprovedMapCard = story(() => ui.cardFrame(ui.mapCard(ui.nextCard)), false, true);
export const SelectedMapCardDark = story(() => ui.cardFrame(ui.mapCard(ui.card, true)), true, true);
export const ConnectedMap = story(() => {
  const map = ui.connectedMap();
  map.classList.add("capture-map");
  return map;
}, false, true);
export const ZoomedOutMap = story(ui.compactMap, false, true);
export const FlowMap = story(ui.mapScene);
export const EvidenceCard = story(ui.evidenceCard);
export const ChangedFileFolders = story(ui.folders);
export const StepHeader = story(ui.stepHeader);
export const DiffToolbar = story(ui.diffToolbar);
export const Diff = story(() => {
  const panel = ui.diffView();
  panel.classList.add("capture-diff");
  return panel;
}, false, true);
export const DiffSelection = story(() => {
  const panel = ui.diffView();
  panel.classList.add("capture-diff", "selected-code");
  return panel;
}, false, true);
export const ReviewFooter = story(ui.reviewFooter);
export const Chat = story(() => ui.sideBar("Chat"));
export const SidebarFiles = story(() => ui.sideBar("Files"));
export const Conversations = story(() => ui.sideBar("Conversations"));
export const Notes = story(() => ui.sideBar("Notes"));
export const RefreshNotice = story(ui.refreshNotice);
export const Shortcuts = story(ui.help);
export const EditPreview = story(ui.editPreview);
export const Review = story(() => ui.fullReview());
export const ReviewWithSidebar = story(() => ui.fullReview("Chat"));
export const ReviewDark = story(() => ui.fullReview("Chat"), true);

export const WindowDashboard = story(() => ui.fullScreen(ui.dashboard()));
export const WindowPullRequestOverview = story(() => ui.fullScreen(ui.overview()));
export const WindowChangedFileFolders = story(() => ui.fullScreen(ui.folders()));
export const WindowSidebarFiles = story(() => ui.fullReview("Files"));
export const WindowConversations = story(() => ui.fullReview("Conversations"));
export const WindowNotes = story(() => ui.fullReview("Notes"));
export const WindowRefreshNotice = story(() => ui.reviewOverlay(ui.refreshNotice(), true));
export const WindowShortcuts = story(() => ui.reviewOverlay(ui.help()));
export const WindowEditPreview = story(() => ui.reviewOverlay(ui.editPreview()));

export const WindowFixtureReview = story(() => ui.fixtureReview(false));
export const WindowFixtureSidebar = story(() => ui.fixtureReview(true));
export const WindowFixtureDark = story(() => ui.fixtureReview(true, true), true);

export const WindowFixtureDashboard = story(() => ui.fixtureScreen("dashboard"));
export const WindowFixtureOverview = story(() => ui.fixtureScreen("overview"));
export const WindowFixtureFolders = story(() => ui.fixtureFolders());
export const WindowFixtureFoldersFiltered = story(() => ui.fixtureFolders(true));
export const WindowFixtureFoldersDark = story(() => ui.fixtureFolders(false, true), true);
export const WindowFixtureGenerating = story(ui.fixtureGenerating);
export const WindowFixtureDiffLargeFont = story(ui.fixtureLargeDiff);
export const WindowFixtureCodeOptions = story(() => ui.fixtureDialog("code-options"));
export const WindowFixtureDiffScrollbars = story(ui.fixtureScrollableDiff);
export const WindowFixtureDiffSearch = story(() => ui.fixtureFolders(false, false, true));
export const WindowFixtureDiffSearchEmpty = story(() => ui.fixtureFolders(false, false, "empty"));
export const WindowFixtureBranchPicker = story(() => ui.fixtureDialog("branch-picker"));
export const WindowFixtureMapOptions = story(() => ui.fixtureDialog("map-options"));
export const WindowFixtureFullConnections = story(() => ui.fixtureReview(false, false, 0, false, "connections"));
export const WindowFixturePullRequestOverview = story(() => ui.fixturePullRequestOverview());
export const WindowFixturePullRequestOverviewDark = story(() => ui.fixturePullRequestOverview(true), true);

export const WindowFixtureFiles = story(() => ui.fixtureReview("Files"));
export const WindowFixtureConversations = story(() => ui.fixtureReview("Conversations"));
export const WindowFixtureNotes = story(() => ui.fixtureReview("Notes"));
export const WindowFixtureRefresh = story(() => ui.fixtureDialog("refresh"));
export const WindowFixtureShortcuts = story(() => ui.fixtureDialog("shortcuts"));
export const WindowFixtureEdit = story(() => ui.fixtureDialog("edit"));
export const WindowFixtureEvidence = story(() => ui.fixtureReview(false, false, 2));
export const WindowFixtureMiddleDrag = story(() => ui.fixtureReview(false, false, 0, true));
export const WindowFixtureDefinition = story(() => ui.fixtureDialog("definition"));
export const WindowFixtureSidebar4k = { ...story(() => ui.fixtureReview(true)), name: "Window Fixture Sidebar 4k" };

export const WindowFixtureDivider = story(() => ui.fixtureDivider("left"));
export const WindowFixtureDividerRight = story(() => ui.fixtureDivider("right"));
export const WindowFixtureDivider4k = { ...story(() => ui.fixtureDivider("wide")), name: "Window Fixture Divider 4k" };

export const WindowFixturePrFinder = story(() => ui.fixtureDialog("pr-finder"));

export const WindowFixtureStartupLoading = story(ui.fixtureStartupLoading);

export const WindowFixturePrHistory = story(ui.fixturePrHistory);
export const WindowFixturePrReviewDraft = story(ui.fixturePrReviewDraft);
