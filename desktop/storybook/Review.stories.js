import appIcon from "../../code-flow.svg";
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
export const WindowFixtureFoldersDown = story(() => ui.fixtureFolders(false, false, false, 5));
export const WindowFixtureFoldersRight = story(() => ui.fixtureFolders(false, false, false, 3));
export const WindowFixtureFoldersFiltered = story(() => ui.fixtureFolders(true));
export const WindowFixtureFoldersDark = story(() => ui.fixtureFolders(false, true), true);
export const WindowFixtureGenerating = story(ui.fixtureGenerating);
export const WindowFixtureDiffLargeFont = story(ui.fixtureLargeDiff);
export const WindowFixtureCodeOptions = story(() => ui.fixtureDialog("code-options"));
export const WindowFixtureDiffScrollbars = story(ui.fixtureScrollableDiff);
export const WindowFixtureDiffSearch = story(() => ui.fixtureFolders(false, false, true));
export const WindowFixtureDiffSearchEmpty = story(() => ui.fixtureFolders(false, false, "empty"));
export const WindowFixtureBranchPicker = story(() => ui.fixtureDialog("branch-picker"));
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
export const WindowFixturePersonalPullRequests = story(ui.fixturePersonalPullRequests);
export const WindowFixtureLinkedFindings = story(() => ui.fixtureLinkedFindings());
export const WindowFixtureWidenedFindingsDark = story(() => ui.fixtureLinkedFindings(true), true);
export const WindowFixtureInboxLoading = story(() => ui.fixturePullRequestListState("loading"));
export const WindowFixtureInboxFiltered = story(() => ui.fixturePullRequestListState("filtered"));
export const WindowFixtureInboxPartial = story(() => ui.fixturePullRequestListState("partial"));
export const WindowFixturePersonalPullRequestsSummarizing = story(() => ui.fixturePullRequestListState("summarizing"));
export const WindowFixturePersonalPullRequestsNoMatches = story(() => ui.fixturePullRequestListState("no-match"));
export const WindowFixturePersonalPullRequestsSignIn = story(() => ui.fixturePullRequestListState("sign-in"));
export const WindowFixtureAuthorPullRequests = story(() => ui.fixturePullRequestListState("author"));
export const WindowFixtureReviewPlan = story(ui.fixtureReviewPlan);
export const WindowFixtureFirstFlowReady = story(() => ui.fixtureFlowGenerationState("ready"));
export const WindowFixtureFlowGenerationPaused = story(() => ui.fixtureFlowGenerationState("paused"));
export const WindowFixtureReviewInboxWithStacks = story(() => ui.fixtureReviewInboxWithStacks());
export const WindowFixtureAlexOldestFirst = story(() => ui.fixtureReviewInboxWithStacks(true));
export const WindowFixtureFlowPreviewSetup = story(() => ui.fixtureFlowPreview("setup"));
export const WindowFixtureFlowPreviewEvidence = story(() => ui.fixtureFlowPreview("ready"));
export const WindowFixtureReviewPlanDark = story(() => ui.fixtureReviewPlan(true), true);

function darkWindow(render) {
  return story(() => {
    const view = render();
    const light = view.querySelector(".theme input");
    if (light) light.checked = false;
    return view;
  }, true);
}
export const WindowFixtureReviewInboxWithStacksDark = darkWindow(() => ui.fixtureReviewInboxWithStacks());
export const WindowFixtureShortcutsDark = darkWindow(() => ui.fixtureDialog("shortcuts"));
export const WindowFixtureFlowPreviewSetupDark = darkWindow(() => ui.fixtureFlowPreview("setup"));

export const WindowFixtureDarkStack = darkWindow(ui.fixtureDarkStack);
export const WindowFixtureOpenError = story(() => ui.fixtureDialog("open-error"));

export const ReturnLanes = story(ui.returnLanes, false, true);
export const ReturnLanesDark = story(ui.returnLanes, true, true);
export const ReturnLanesDefault = story(() => ui.returnLanes(.85), false, true);
export const ReturnLanesDefaultDark = story(() => ui.returnLanes(.85), true, true);

export const ReviewGoals = story(() => ui.reviewGoals());
export const ReviewGoalsExpanded = story(() => ui.reviewGoals(true), true);

export const WindowFixtureSourceFallback = story(() => ui.fixtureFlowGenerationState("fallback"));
export const WindowFixtureResumingFlows = story(() => ui.fixtureFlowGenerationState("resume"));

export const WindowFixtureRecoveredOrder = story(() => ui.fixtureRecoveredOrder());
export const WindowFixtureRecoveredOrderPrevious = story(() => ui.fixtureRecoveredOrder(true));
export const WindowFixtureRestoredFindings = story(() => ui.fixtureLinkedFindings());
export const WindowFixtureLongFinding = story(() => ui.fixtureLinkedFindings(false, true));
export const WindowFixtureLongFindingDark = story(() => ui.fixtureLinkedFindings(false, true, true), true);
export const WindowFixtureLongReviewPlan = story(() => ui.longReviewPlan());
export const WindowFixtureLongReviewPlanDark = story(() => ui.longReviewPlan(true), true);
export const WindowFixtureLongExplanationLaptop = story(() => ui.fixtureLinkedFindings(false, true));
export const WindowFixtureEvidenceFirst = story(() => ui.fixtureEvidenceAdvance(false));
export const WindowFixtureEvidenceAdvanced = story(() => ui.fixtureEvidenceAdvance(true));
export const WindowFixtureChatLongAttachment = story(() => ui.longAttachment(), true);
export const WindowFixtureChatSending = story(() => ui.streamingChat(false, false, true));
export const WindowFixtureStreamingChat = story(() => ui.streamingChat());
export const WindowFixtureChatScrolledUp = story(() => ui.streamingChat(true));
export const WindowFixtureChatStopped = story(() => ui.streamingChat(false, true));
export const ReturnLanesNeighbor = story(() => ui.returnLanes(1, true), false, true);
export const ReturnLanesNeighborDark = story(() => ui.returnLanes(1, true), true, true);
export const ReturnLanesNeighborDefault = story(() => ui.returnLanes(.85, true), false, true);
export const ReturnLanesNeighborDefaultDark = story(() => ui.returnLanes(.85, true), true, true);

export const WindowsTaskbarIcon = story(() => {
  const tile = document.createElement("div");
  tile.className = "capture-map";
  tile.style.cssText = "width:48px;height:48px;display:grid;place-items:center;background:#edf1f5";
  tile.append(Object.assign(new Image(24, 24), {src: appIcon, alt: "Code Flow"}));
  return tile;
});

export const WindowFixtureChatPasted = story(ui.pastedChat);

export const WindowFixtureChatBeforeSend = darkWindow(() => ui.chatSendTransition(false));
export const WindowFixtureChatAfterSend = darkWindow(() => ui.chatSendTransition(true));

export const WindowFixtureDiffSearchReturn = story(ui.searchReturn);
export const WindowFixtureDiffSearchDark = darkWindow(() => ui.fixtureFolders(false, true, true));

export const WindowFixtureSourceOutsideDiff = darkWindow(ui.sourceOutsideDiff);

export const WindowFixtureMethodDefinition = story(ui.methodDefinition);

export const WindowFixtureMethodDefinitionDark = darkWindow(ui.methodDefinition);

export const WindowFixtureIdentifierSelection = story(() => ui.identifierReview());
export const WindowFixtureIdentifierDefinition = story(() => ui.identifierReview(true));

export const WindowFixtureFindingThread = story(ui.findingThread);
export const WindowFixtureStackRefreshing = darkWindow(() => ui.fixtureDarkStack(true));
export const WindowFixtureStackUpdated = story(() => ui.fixtureDarkStack());

export const WindowFixtureInboxOpenActions = story(ui.inboxOpenActions);

export const SharedCalls = story(() => ui.sharedCalls(), false, true);
export const SharedCallsDefaultDark = story(() => ui.sharedCalls(.85), true, true);
