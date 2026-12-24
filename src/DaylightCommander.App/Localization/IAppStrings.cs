using DaylightCommander.Domain;
using DaylightCommander.Services;

namespace DaylightCommander.App.Localization;

/// <summary>
/// 화면에 보이는 모든 문구 (conventions localization.md의 ARB에 해당하는 C# 판).
/// <list type="bullet">
/// <item>한국어(<see cref="KoreanStrings"/>)가 기준이고 영어(<see cref="EnglishStrings"/>)는 <b>모든 항목</b>을 가져야 한다.
/// 인터페이스라서 빠뜨리면 컴파일이 실패한다 — Flutter의 "누락 번역은 CI에서 막는다"를 컴파일 단계에서 지킨다.</item>
/// <item>이름은 PascalCase에 화면 이름을 접두어로 붙인다 (<c>PaneEmpty</c>, <c>SettingsMode</c>).</item>
/// <item>값이 들어가는 문구는 메서드다 (<c>PaneItemCount(n)</c>). 복수형·어순은 언어가 정한다.</item>
/// <item>앱 표시 이름은 번역하지 않는다. <c>AppIdentity.DisplayName</c>을 인자로 받는다.</item>
/// <item>한국어 문체는 간결한 명사형이나 해요체, 영어 버튼·메뉴는 Title Case, 문장은 Sentence case (localization.md §7).</item>
/// </list>
/// </summary>
public interface IAppStrings
{
    // 공통
    string CommonCancel { get; }
    string CommonConfirm { get; }

    // 앱 바
    string AppBarNewWindow { get; }
    string SettingsTooltip { get; }
    string TreeTooltip { get; }

    // 설정 창
    string SettingsWindowTitle(string appName);
    string SettingsSectionAppearance { get; }
    string SettingsMode { get; }
    string SettingsModeSystem { get; }
    string ThemeLight { get; }
    string ThemeDark { get; }
    string SettingsPalette { get; }
    string PaletteSaturn { get; }
    string PaletteTeal { get; }
    string PaletteAmber { get; }
    string PaletteRose { get; }
    string PaletteSlate { get; }
    string PaletteHighContrast { get; }
    string SettingsFont { get; }
    string FontDefaultOption(string name);
    string FontSearchHint { get; }
    string SettingsFontSize { get; }
    string SettingsFontSizeHint { get; }
    string SettingsLanguage { get; }
    string SettingsFileIcons { get; }
    string FileIconsApp { get; }
    string FileIconsSystem { get; }
    string FileIconsHint { get; }
    string LanguageSystemShort { get; }

    // 설정 창: 편집기
    string SettingsSectionEditor { get; }
    string EditorTitle { get; }
    string EditorBuiltin { get; }
    string EditorExternal { get; }
    string EditorNotReady { get; }
    string EditorExternalHint { get; }
    string EditorExecutableNone { get; }
    string EditorChoose { get; }
    string EditorClear { get; }
    string EditorChooseTitle { get; }

    // 패널
    string PaneLoading { get; }
    string PaneEmpty { get; }
    string PaneNoMatches { get; }
    string PaneOpenError(string error);
    string PaneItemCount(int count);
    string PaneSelectedCount(int count);
    string DragGhostOthers(int others);
    string PaneFilter(string query);
    /// <summary>상태 표시줄의 디스크 용량. 값은 이미 단위까지 붙은 글이다 (<c>120.3 GB</c>).</summary>
    string PaneDiskFree(string free);
    string PaneDiskTooltip(string free, string total, int usedPercent);
    string PaneBackTooltip { get; }
    string PaneForwardTooltip { get; }
    string PaneUpTooltip { get; }
    string PaneRefreshTooltip { get; }
    string PaneShowHiddenTooltip { get; }
    string PaneViewTooltip { get; }
    string PaneViewList { get; }
    string PaneViewSmallThumbs { get; }
    string PaneViewLargeThumbs { get; }
    string DriveTooltip { get; }
    string ColumnName { get; }
    string ColumnSize { get; }
    string ColumnModified { get; }

    // 즐겨찾기·최근 방문
    string BookmarkTooltip { get; }
    string BookmarkNone { get; }
    string BookmarkRemoveTooltip { get; }
    string BookmarkAddCurrent { get; }
    string BookmarkRemoveCurrent { get; }
    string RecentTooltip { get; }
    string RecentNone { get; }
    string RecentClear { get; }

    // 명령 모음 (앱 바 아래 도구 모음). 단축키는 툴팁에 붙는다
    string CmdNew { get; }
    string CmdRename { get; }
    string CmdView { get; }
    string CmdEdit { get; }
    string CmdCopy { get; }
    string CmdMove { get; }
    string CmdDelete { get; }
    string CmdNewFolder { get; }
    string CmdNewFile { get; }
    string CmdCompress { get; }
    string CmdExtract { get; }
    string CmdProperties { get; }
    string CmdPatternSelect { get; }

    // 대화상자
    string DialogRenameTitle { get; }
    string DialogNewFolderTitle { get; }
    string DialogNewFileTitle { get; }
    string TransferCopyTitle { get; }
    string TransferMoveTitle { get; }
    string DropMovePrompt(string what, string destination);
    string TransferPrompt(FileOperationKind kind, string what);
    string DeleteTrashTitle { get; }
    string DeletePermanentTitle { get; }
    string DeleteTrashPrompt(string what);
    string DeletePermanentPrompt(string what);
    string DeleteMore(int count);
    string DeleteTrashAction { get; }
    string DeletePermanentAction { get; }

    /// <summary>"'a.txt'" 또는 "3개 항목". 한 개면 이름, 여러 개면 개수.</summary>
    string ItemsWhat(int count, string firstName);

    // 이름 충돌
    string ConflictTitle { get; }
    string ConflictExisting { get; }
    string ConflictNew { get; }
    string ConflictApplyAll { get; }
    string ConflictOverwrite { get; }
    string ConflictKeepBoth { get; }
    string ConflictSkip { get; }
    string ConflictFolderInfo(string modified);
    string ConflictInfoUnavailable { get; }

    // 작업 패널
    string JobsClearFinished { get; }
    string JobsCancel { get; }
    string JobQueued { get; }
    string JobRunning { get; }
    string JobDone { get; }
    string JobFailed { get; }
    string JobCancelled { get; }
    string JobTitle(JobLabel label);
    string JobFailureSummary(IReadOnlyList<OperationFailure> failures, FileError? error);

    // 뷰어 (F3)
    string ViewerNormalView { get; }
    string ViewerHexView { get; }
    string ViewerZoomIn { get; }
    string ViewerZoomOut { get; }
    string ViewerZoomFit { get; }
    string ViewerImageHint { get; }
    string ViewerUnsupported { get; }
    string ViewerOpenWithDefaultApp { get; }
    string ViewerLoadError(string error);
    string ViewerImageLoadError(string error);
    string ViewerHexTruncatedNote(int kb);
    string ViewerTextTruncatedNote(int kb);

    // 에디터 (F4)
    string EditorSave { get; }
    string EditorSaveAs { get; }
    string EditorDontSave { get; }
    string EditorUnsavedTitle { get; }
    string EditorUnsavedBody(string name);
    string EditorExternalChangedTitle { get; }
    string EditorExternalChangedBody { get; }
    string EditorOverwrite { get; }
    string EditorSaveFailed(string error);
    string EditorUploadFailed(string error, string tempPath);
    string EditorRemoteChangedBody { get; }
    string EditorLoadFailed(string error);
    string EditorFind { get; }
    string EditorFindHint { get; }
    string EditorReplaceHint { get; }
    string EditorReplace { get; }
    string EditorReplaceAll { get; }
    string EditorMatchCase { get; }
    string EditorRegex { get; }
    string EditorPrevMatch { get; }
    string EditorNextMatch { get; }
    string EditorToggleReplace { get; }
    string EditorNoMatches { get; }
    string EditorMatchCount(int current, int total);
    string EditorWordWrap { get; }
    string EditorGoToLine { get; }
    string EditorGoToLineHint(int max);
    string EditorStatusPosition(int line, int column);
    string EditorStatusSelected(int count);
    string EditorHighlightOff { get; }
    string EditorSaveAsHint { get; }
    string EditorOverwriteExistingBody(string name);
    string EditorReadOnlyBinary { get; }
    string EditorUndo { get; }
    string EditorRedo { get; }
    string EditorMenuView { get; }
    string EditorCut { get; }
    string EditorCopy { get; }
    string EditorPaste { get; }
    string EditorPreviewTooltip { get; }
    string EditorGroupFile { get; }
    string EditorGroupEdit { get; }
    string EditorGroupFind { get; }
    string EditorScClose { get; }
    string EditorScSelectAll { get; }
    string EditorScDeleteLine { get; }

    // 정보 창·속성
    string AboutTooltip { get; }

    // macOS 앱 메뉴 (메뉴 막대의 앱 이름 메뉴) — macOS 표준 이름
    string MacMenuAbout(string app);
    string MacMenuSettings { get; }
    string MacMenuHide(string app);
    string MacMenuHideOthers { get; }
    string MacMenuShowAll { get; }
    string MacMenuQuit(string app);
    string AboutTagline { get; }
    string AboutDescription { get; }
    string AboutVersion(string version, int build);
    string AboutOpenSourceLicenses { get; }
    string AboutRepository { get; }
    string AboutClose { get; }

    // 업데이트
    string UpdateCheckButton { get; }
    string UpdateChecking { get; }
    string UpdateAvailableTitle { get; }
    string UpdateAvailableBody(string appName, string current, string latest);
    string UpdateReleaseNotes { get; }
    string UpdateMoreChanges(int count);
    string UpdateViewReleaseNotes { get; }
    string UpdateNow { get; }
    string UpdateLater { get; }
    string UpdateSkipVersion { get; }
    string UpdateDownloading { get; }
    string UpdateVerifying { get; }
    string UpdateDownloadProgress(string received, string total);
    string UpdateCancel { get; }
    string UpdateFailedTitle { get; }
    string UpdateCheckFailedTitle { get; }
    string UpdateErrorNetwork { get; }
    string UpdateErrorChecksum { get; }
    string UpdateErrorInstall { get; }
    string UpdateErrorGeneric { get; }
    string UpdateUpToDateTitle { get; }
    string UpdateUpToDateBody(string version);
    string UpdateUnavailableTitle { get; }
    string UpdateUnavailableBody(string latest);
    string UpdateOpenReleasePage { get; }
    string UpdateMacosOpenedTitle { get; }
    string UpdateMacosOpenedBody(string appName);
    string UpdateWindowsInstallTitle { get; }
    string UpdateWindowsInstallBody(string appName);
    string UpdateQuitApp(string appName);
    string UpdateLinuxInstallTitle { get; }
    string UpdateLinuxInstallBody(string appName);
    string UpdateQuitAndInstall { get; }
    string UpdateBusyTitle { get; }
    string UpdateBusyBody { get; }
    string LicensesTitle { get; }
    string LicensesProject { get; }
    string LicensesNote { get; }
    string PropTitle(string name);
    string PropMultiName(int count);
    string PropName { get; }
    string PropLocation { get; }
    string PropKind { get; }
    string PropKindFolder { get; }
    string PropKindFile { get; }
    string PropKindFileExt(string ext);
    string PropKindMixed { get; }
    string PropLinkTarget { get; }
    string PropSize { get; }
    string PropSizeValue(string formatted, long bytes);
    string PropContains { get; }
    string PropContainsValue(int files, int folders);
    string PropCreated { get; }
    string PropModified { get; }
    string PropAccessed { get; }
    string PropAttributes { get; }
    string PropReadOnly { get; }
    string PropHidden { get; }
    string PropSystem { get; }
    string PropCalculating { get; }
    string PropIncomplete { get; }

    // 우클릭 메뉴
    string ContextOpen { get; }
    string ContextOpenWithDefault { get; }
    string ContextView { get; }
    string ContextEdit { get; }
    string ContextRename { get; }
    string ContextCopy { get; }
    string ContextDuplicate { get; }
    /// <summary>패널 우클릭 메뉴의 클립보드 동작 (단축키를 함께 보인다).</summary>
    string ContextClipboardCut { get; }
    string ContextClipboardCopy { get; }
    string ContextClipboardPaste { get; }
    string ContextMove { get; }
    string ContextDelete { get; }
    string ContextProperties { get; }
    string ContextCompressWithDoveZip { get; }
    string ContextExtractWithDoveZip { get; }
    string ContextBookmark { get; }
    string TreeMenuCut { get; }
    string TreeMenuCopy { get; }
    string TreeMenuPaste { get; }
    string TreeMenuDelete { get; }
    string CompareOnTooltip { get; }
    string CompareOffTooltip { get; }
    string SyncBidirectional { get; }
    string SwapPanesTooltip { get; }
    string SyncPathRightTooltip { get; }
    string SyncPathLeftTooltip { get; }
    string TerminalTooltip { get; }
    string PatternSelectTitle { get; }
    string PatternHint { get; }
    string PatternDeselect { get; }
    string PatternAdd { get; }
    string NetworkTooltip { get; }
    string NetworkConnectSftp { get; }
    string NetworkRemoveProfile { get; }
    string ConnectTitle { get; }
    string NetworkConnectFtp { get; }
    string NetworkConnectWebDav { get; }
    string ConnectPath { get; }
    string ConnectPathHint { get; }
    string ConnectProtocol { get; }
    string ConnectAnonymous { get; }
    string ConnectHost { get; }
    string ConnectHostHint { get; }
    string ConnectPort { get; }
    string ConnectUser { get; }
    string ConnectPassword { get; }
    string ConnectSave { get; }
    string ConnectButton { get; }
    string ConnectBusy { get; }
    string NetworkDisconnect(string server);
    string SinglePaneTooltip { get; }
    string DualPaneTooltip { get; }
    string DockedPaneTooltip(string path);
    string SyncUseLeft { get; }
    string SyncUseRight { get; }
    string SyncDiffToRight(int count);
    string SyncDiffToLeft(int count);
    string SyncConflictTitle(string name);
    string SyncConflictLeft(string size, string modified);
    string SyncConflictRight(string size, string modified);
    string ContextReveal { get; }
    string ContextCopyPath { get; }

    // 오류
    string FileErrorText(FileError error);
}
