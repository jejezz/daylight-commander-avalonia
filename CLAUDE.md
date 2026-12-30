# Daylight Commander (Avalonia)

C#/Avalonia 파일 매니저. 계획·결정·위험은 [ROADMAP.md](ROADMAP.md). **지금 위치: A·1~5단계 완료. 6단계(패널 분리)는 보류하고 7단계(뷰어·에디터)를 진행 중 — 7a 뷰어(F3) 완료, 7b 내장 에디터(F4) 구현됨·확인 대기. 제품 마무리 9a(정보·속성·릴리스 워크플로) 구현됨·확인 대기.**

- **이 프로젝트가 기준이다.** 예전 Flutter·Kotlin 판은 더 이상 명세가 아니며 참고하지 않는다. 동작 판단은 현재 코드와 사용자 요청에 따른다.
- **Look and feel**은 UI_UX.md, 규약 `conventions/ui-ux.md`, `theming.md`를 따른다. 색은 `{DynamicResource AppBg...}`로만 읽는다.
- **창 정책**: 독립 `Window`가 이로우면 대화상자 대신 창으로 (설정·뷰어·편집기·터미널·작업 목록). 짧은 모달 질문은 대화상자.
- **제목 표시줄과 앱 바**: 규약 `title-bar.md`를 적용했다(2026-12-30). OS가 그리는 제목 표시줄을 `Platform/TitleBarStyle`(규약 템플릿 사본)이 바로 아래 면과 같은 색으로 칠하고, 창 테두리는 구분선 색을 섞은 색이다. 주 창·뷰어·편집기는 앱 바에 이름이 있어 제목을 숨기고(둘째 창부터의 `#번호`는 앱 바에 보인다), 설정·속성·라이선스는 제목을 둔다. 새 OS 창을 만들면 생성자에서 `TitleBarStyle.Attach`를 부른다. macOS는 **미확인**, Linux는 그대로다.
- 구조: `Presentation(App) → Services → Domain ← Data`. 프로젝트로 나눠 의존 방향을 컴파일러가 지킨다. `Services`는 application 계층이다
  (Avalonia의 `Application` 클래스와 이름 충돌을 피함). Domain/Services/Data/App/Tests 프로젝트가 있다.
- **NativeAOT가 기본 배포 형태.** 의존성을 추가할 때마다 `scripts\publish-aot.ps1`로 AOT 게시가 되는지 확인한다.
  JSON은 `System.Text.Json` 소스 생성기, P/Invoke는 `LibraryImport`. 뷰모델은 `CommunityToolkit.Mvvm`.
- 앱 아이콘은 옆으로 긴 노란 폴더 하나 + 오른쪽 아래 고양이 발자국 도장이다(2026-12-18, 규약 icons.md의 "도장 방식"). `python3 tool/icon/make_commander_icon.py`가 직접 그려
  `assets/icon/`, `src/DaylightCommander.App/Assets/app_icon.ico·png`, `installer/macos/app_icon_1024.png`(`package-macos.sh`가 .icns로 만든다), `installer/linux/app_icon.png`을 만든다.
  판은 크림색 단색, Windows·Linux는 판 없이 폴더만. 손으로 고치지 않는다. `tool/icon/generate_icons.py`는 공통 파일 사본이라 건드리지 않는다(고양이 원본은 쓰지 않는다).
- 정체성·버전은 `Directory.Build.props` 하나 (`AppIdentity`/`AppVersion`이 어셈블리 메타데이터로 읽음).
  식별자 `art.zoomon.daylightcommander.avalonia`, 설정 폴더 `DaylightCommanderAvalonia`, 실행 파일 `DaylightCommander`.
- **개발 흐름 (코딩 → 테스팅 → 릴리징, `conventions/branching.md`)**: 계획 → 소스 → 단위 테스트와 가능한 자체 검증까지 Claude가 worktree 브랜치에서
  하고, 끝나면 **Claude가 커밋해 `staging`에 병합**한다 (없으면 `origin/main`에서 만든다). 사용자는 `staging`만 Taskbench 러너로 빌드·실행해
  눈으로 확인한다. OK가 나면 worktree를 지우고 `staging → main` PR을 올린다. PR 병합·버전 올림·릴리스 패키지는 사용자가 Taskbench로 한다.
  `main`은 직접 바꾸지 않는다. 앱 창은 요청받을 때만 띄운다. 한 번에 한 단계. 자체 검증으로 못 본 것(화면·Windows 설치 등)은 병합할 때 알린다.
- 테스트: `dotnet test DaylightCommander.slnx` (앱이 실행 중이면 실행 파일이 잠겨 App 빌드가 실패하므로 `dotnet test tests\<프로젝트>`로 개별 실행). 실행: `dotnet run -c Release --project src\DaylightCommander.App`.
- 설정은 `%APPDATA%\DaylightCommanderAvalonia\settings.json`. 화면 문구는 `IAppStrings`(ko/en, `Localization/`), XAML은 `{DynamicResource Str.*}`,
  코드는 `Strings.Current`로 읽는다 (새 문구는 인터페이스 → 한국어 → 영어 순으로 모두 추가, 빠뜨리면 컴파일 오류).
- **업데이트**: Flutter 앱들과 같은 방식(`jejezz/application-release-templates`의 `app_updater` + `update_service`)을 옮겼다. 서버(`introduce-public-repos`의
  `/api/update`)에 묻고 → 동의 → 내려받아 SHA-256 검증 → OS 설치기. 코드는 `Services/Updates/`(클라이언트·정책·설치기)와 `App/Updates/`(흐름·대화상자),
  문구는 `Update*`. 서버 주소는 `Directory.Build.props`의 `AppUpdateServer`(빌드 때 `-p:AppUpdateServer=`로 바꿈, 빈 값이면 끔). 서버가 앱을 아는 이름은
  저장소 이름(`AppIdentity.UpdateAppId`). 자동 확인은 시작 5초 뒤 하루 1회, 수동은 정보 창의 [업데이트 확인].
- 임시 시험 코드는 5단계에서 모두 지웠다 (`Trace`, 모드·색 순환 버튼, 뷰어 창). 뷰어는 7단계.

## 창 크롬(타이틀바)·대화상자 단추 정책

원문: `snapdock-flutter/docs/WINDOW_CHROME.md` (Daylight 앱 공통, 여기에 복사하지 않는다. 규약은 application-release-templates `conventions/`의 UI 문서 참고). 요약:

- 사용자가 "다른 창"으로 따로 놓고 쓰면 OS 창(타이틀바 있음), 하던 일에 딸린 질문·정보면 타이틀바 없는 모달.
- **A 인-윈도 모달**(정보, 확인·취소·삭제·이름 입력·충돌·연결·패턴 선택, 업데이트 확인/진행/안내, 오류) = `DialogBase`를 상속한다. 타이틀바 없음, 둥근 테두리(`App.axaml`의 `Window.dialog` 템플릿), 가로 최대 440 내외, Esc로 닫기(진행 창은 `OnEscape` 덮어쓰기), 제목은 본문 첫 줄에만 둔다. 새 대화상자를 일반 `Window`로 만들지 않는다.
- **B 독립 창**(뷰어·편집기·설정·속성·라이선스 목록) = OS 타이틀바 그대로. **C** 메인 창. 경계가 애매하면 A로 시작.
- 단추(`App.axaml` 한 곳에서만 정의): 주 동작 하나는 `Button.accent`(채운 알약, 맨 오른쪽), 보조 동작은 대화상자 안에서 자동으로 배경 없는 강조색 글자 단추(`Window.dialog` 안 일반 `Button`, 밖에서는 `Classes="text"`). 보조 동작을 회색 칩으로 그리지 않는다. 파괴 동작은 `accent danger`.
- 별도 스크림(부모 어둡게)은 아직 없다 — 대화상자는 borderless `Window`(CenterOwner, 작업 표시줄 없음)이다.

## 앱 간 연동 (Daylight 앱끼리)

- 다른 Daylight 앱은 공용 등록 파일(Windows `%APPDATA%\Daylight\apps.json`)로 찾는다 — `Services/Interop/AppRegistry.cs`
  (규약 `conventions/interop.md`, Flutter 앱의 `lib/interop/app_registry.dart`와 같은 파일 형식). 앱이 없으면 메뉴를 숨기고 내장 기능만 쓴다.
- Dove Zip: `DoveZipBridge`가 등록 파일에서 찾아 `--compress-here` / `--extract-here`로 부른다(우클릭 메뉴 "Dove Zip으로 압축/풀기", Windows 전용).
  내장 zip 압축·풀기는 그대로 둔다. 끝나면 두 패널을 새로 읽는다 (`HomeState.CompressWithDoveZipAsync`).
- Daylight Terminal: `TerminalLauncher`가 등록돼 있으면 `--cwd <폴더>`를 첫 후보로 시도하고, 없거나 실패하면 OS 터미널로 물러난다.
- 등록 파일 읽기·쓰기는 `JsonDocument`/`Utf8JsonWriter`라 NativeAOT에서도 리플렉션이 필요 없다(AOT 게시는 아직 돌려 보지 않았다).
