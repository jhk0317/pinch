# Pinch for Windows: 디자인

- 작성일: 2026-12-04
- 상태: 승인됨 (2026-12-04, 사용자 "바로 시작")
- 기준 문서: `docs/superpowers/specs/2026-11-29-menubar-clawd-design.md` (이하 "Mac 문서"). 이 문서는 **Windows에서 달라지는 것만** 적는다. 적지 않은 동작은 Mac 문서를 그대로 따른다.
- 시안: `docs/superpowers/specs/mockups/2026-12-04-windows-taskbar.html` (작업표시줄 시안 A·B·C, 브라우저로 연다)

## 1. 왜 만드는가

Mac용 Pinch가 해결하는 문제(어느 Claude Code 세션이 끝났는지 몰라 시간을 버리는 것, Mac 문서 §1)는 Windows에서 Claude Code를 쓰는 사람에게도 똑같이 있다. 사용자는 Windows 버전을 **Mac 버전과 같이 배포해서, Windows 사용자가 GitHub 릴리스에서 내려받아 쓰게** 하려고 한다. 사용자 본인이 매일 쓰는 용도가 아니라 공개 배포용이다. 사용자에게 테스트용 Windows PC가 있다.

**성공 기준:** Windows 11 PC에서 Windows Terminal로 세션 3개를 돌리며 유튜브를 보던 중에 한 세션이 끝난다. 1초 안에 작업표시줄의 Clawd가 위로 튀어나와 세션 이름과 소리로 알린다. 한 번 누르면 그 세션이 있는 터미널 창이 앞으로 온다. 작업표시줄에서는 늘 세션·주간 사용량이 보인다.

## 2. 목표, 비목표, 반목표

**목표**
- Mac 버전과 같은 경험: 세션 상태 추적, Clawd 알림 연출과 기분 9가지, 말풍선, 소리 10종, 스누즈, 사용량과 기준치 점프, 설정, 첫 실행, 제거, 자동 업데이트, 한국어·영어.
- Clawd와 사용량이 작업표시줄에 함께 사는 위젯(§5.1).
- Windows에서 바로 돌리는 Claude Code와 WSL 안에서 돌리는 Claude Code를 둘 다 지원.
- Mac과 같은 릴리스, 같은 버전 번호로 배포.

**비목표 (이번에 안 함)**
- Linux.
- ARM64 전용 빌드. ARM64 Windows PC는 x64 빌드를 에뮬레이션으로 돌린다(§9).
- Windows Terminal에서 **정확한 탭**까지 이동하는 것을 보장하는 일. 확인되는 경우에만 한다(§5.3).
- 회의 앱(Zoom, Teams 등)의 화면 공유를 앱별로 감지하는 일(§5.4).
- winget, Chocolatey 등록. 나중에 한다.

**반목표 (기능은 돌아가도 이렇게 되면 실패)**
- Mac 문서 §2의 반목표 전부(세션을 느리게 함, 포커스 뺏기, 기존 hook 망가뜨리기, 쓸데없는 알림).
- 작업표시줄을 망가뜨리는 것: 작업표시줄 아이콘 위에 위젯이 겹쳐 앱을 못 누르게 되거나, 탐색기가 재시작된 뒤 위젯이 엉뚱한 곳에 남는 것.
- Mac과 Windows의 규칙이 몰래 어긋나는 것: 같은 이벤트에 한쪽만 알리거나, 사용량 기준치가 다르게 동작하는 것(§6.5).
- 설치에 관리자 권한을 요구하는 것.

## 3. 고려한 방법 (Approaches)

**만드는 방법** (사용자가 A를 고름)

| 방법 | 장점 | 단점 | 결정 |
|---|---|---|---|
| A. 같은 저장소에 C#(.NET) Windows 앱을 따로 만들고, 핵심 규칙을 C#으로 옮긴다 | 트레이, 투명 창, 작업표시줄 위젯, 설정 창을 Windows에서 흔한 방법으로 만든다. Sparkle 피드를 읽는 C# 업데이터가 있다. WSL은 같은 Windows 도우미(.exe)를 부르면 된다. | 규칙이 Swift와 C# 두 벌이 된다. 공유 테스트 예제(§6.5)로 막는다. | **채택** |
| B. Swift를 Windows에서 그대로 컴파일한다 | 핵심 로직과 테스트를 한 벌로 유지한다. | Swift로 Windows 화면을 만드는 도구가 빈약하다. 트레이·투명 창·설정 창을 저수준 API로 직접 짜야 하고, Swift 런타임을 같이 배포해야 한다. 공개 배포용으로 위험하다. | 기각 |
| C. Electron이나 Tauri로 Mac까지 새로 만든다 | 한 벌로 두 OS를 지원한다. | 이미 다듬은 Mac 앱을 버린다. | 기각 |

**사용량을 어디에 보여줄지** (시안 `windows-taskbar.html`, 사용자가 A와 C를 고름)
- 참고한 앱: CodeZeno/Claude-Code-Usage-Monitor. 작업표시줄의 시계 옆 ︿ 왼쪽에 작은 창을 붙여 넣는 방식이다. TrafficMonitor 같은 앱도 같은 방식을 쓴다.
- A: Clawd와 사용량 두 줄(5h·7d)이 위젯에 함께 있다. C: Clawd 옆에 숫자 하나만(Mac 메뉴바와 같다).
- **A와 C를 둘 다 만들고 설정에서 고르게 한다.**
- 기각: B(위젯에는 사용량만, Clawd는 트레이 아이콘). Windows 11은 새 트레이 아이콘을 기본으로 ︿ 안에 숨기기 때문에 Clawd가 안 보인 채로 시작한다.

**Windows 코드 서명** (사용자가 "3 → 1"을 고름)
- 서명 없이 첫 버전을 낸다. 설치 파일을 열면 SmartScreen의 "Windows의 PC 보호" 경고가 뜨고, "추가 정보 → 실행"으로 넘어간다. README에 이 안내를 적는다.
- 저장소를 공개하면서 SignPath Foundation(오픈소스 무료 서명)에 신청한다. 승인되면 서명을 붙인다. 이때 게시자 이름은 "SignPath Foundation"으로 표시된다.
- 그래서 릴리스 파이프라인은 서명 설정이 있으면 서명하고, 없으면 건너뛰게 만든다.
- **Smart App Control (사용자 결정, 2026-12-04):** 이 기능이 켜진 Windows 11 PC는 서명 없는 프로그램을 예외 없이 막는다. 설치 파일도, Claude Code가 부르는 `notifier-hook.exe`도 막힌다. 그래도 서명을 기다리지 않고 첫 버전을 공개한다.
  - 앱은 도우미가 막혔다는 것을 알아차려 "Smart App Control이 도우미를 막고 있어요"라고 알린다. 예를 들어 이벤트가 하나도 오지 않거나 실행 오류가 나는 경우다. 앱 자체가 막히면 README 안내에 맡긴다.
  - SignPath 서명이 승인되면 그 사용자들도 쓸 수 있다.
- 검토하고 뺀 것: Azure Artifact Signing은 개인 개발자를 미국·캐나다만 받는다. 유료 인증서(연 20~50만 원)는 사용자가 고르지 않았다.

## 4. 사용자가 정한 것

| 항목 | 결정 |
|---|---|
| 대상 | 공개 배포. Windows 사용자가 GitHub 릴리스에서 내려받는다 |
| 배포 | Mac과 같은 릴리스, 같은 버전 번호 |
| 만드는 방법 | C#(.NET) 별도 앱, 같은 저장소 (A) |
| 작업표시줄 | Clawd + 사용량 위젯. "자세히(A, 두 줄)"와 "간단히(C, 숫자 하나)"를 설정에서 고른다 |
| 서명 | 처음엔 서명 없이, 저장소 공개 후 SignPath Foundation |
| 테스트 | 사용자의 Windows PC에서 확인한다 |

## 5. 동작 (Windows에서 달라지는 것)

### 5.1 작업표시줄 위젯

- **자리:** 주 모니터 작업표시줄의 알림 영역(︿, 시스템 아이콘, 시계) 바로 왼쪽. 작업표시줄 안에 자식 창으로 붙여 넣는다. 붙여 넣기가 안 되는 환경에서는 같은 자리에 맨 위 창으로 띄운다.
- **내용:**
  - Clawd: Mac 메뉴바 Clawd와 같다. 작업 중이면 타자, 확인 안 한 세션 수 배지, hook이 고장 나면 당황한 눈과 빨간 "!", 스누즈 중이면 조는 모습, 깜빡임·두리번(Mac 문서 §5.5, §5.9).
  - 사용량, 스타일 "자세히"(기본값): `5h [막대] 42% · 1h 20m` / `7d [막대] 11% · 월 09:00` 두 줄.
  - 사용량, 스타일 "간단히": Mac 메뉴바와 같은 숫자 하나. 주간이 더 급하면 "W 85%"(Mac 문서 §5.11).
  - 색은 Mac 규칙 그대로 **페이스**를 따른다(Mac 문서 §5.11 "페이스"): 초록, 노랑, 빨강. 숫자와 막대 모두 이 색이고, "간단히"의 숫자는 세션과 주간 중 페이스 상태가 더 나쁜 쪽이다(같으면 세션). 규칙은 `Pinch.Core`의 `UsagePace`, `UsageDisplay.MenuBar`에 이미 있다. (2026-12-06 고침: 처음에는 "기준치를 넘으면 주황, 95% 이상이면 빨강"이었는데, Mac이 0.4.0에서 페이스로 바뀌었다.)
  - "언제 보일지(항상 / 노랑이나 빨강일 때만 / 끄기)"는 Mac 설정을 그대로 쓴다. 사용량을 꺼도 Clawd는 위젯에 남는다.
  - Clawd가 알리러 나가 있는 동안 위젯의 Clawd 자리는 비운다(Mac과 같다). 위젯 너비는 그대로 둔다.
- **누르면:** 메뉴가 뜬다. 맨 위에 사용량, 그 아래에 세션 목록, 스누즈, 설정, 종료 순서다(Mac 문서 §5.5, §5.11). 마우스를 올리면 툴팁으로 사용량과 리셋 시각을 보여준다.
- **트레이 아이콘도 둔다(제 판단):** 위젯이 어떤 이유로 안 보일 때 메뉴와 설정으로 들어가는 길이다. Windows 11에서는 기본으로 ︿ 안에 숨어 있어도 괜찮다.
- **반드시 처리할 경우:**
  - 탐색기가 재시작되면 위젯을 다시 붙인다.
  - 작업표시줄 아이콘을 왼쪽 정렬했거나 아이콘이 많아도 앱 버튼과 겹치지 않게 한다. 자리가 모자라면 "간단히"로 줄이고, 그래도 모자라면 Clawd만 남긴다.
  - 작업표시줄이 자동 숨김이면 함께 숨고 함께 나온다.
  - 전체 화면 앱이 앞에 있으면 위젯을 숨긴다. 알림은 그대로 뜬다(§5.2).
  - 작업표시줄의 밝은/어두운 테마를 따라 글자색을 바꾼다.
  - DPI 배율(100~200%)에서 Clawd 픽셀이 흐려지지 않게 정수 배율로 그린다.
  - 작업표시줄이 위나 옆에 있는 경우는 Windows 10에서만 생긴다. 이때는 위젯을 맨 위 창으로 띄워도 된다.

### 5.2 알림 연출

- Mac 문서 §5.2, §5.3, §5.9를 그대로 따르되 **방향만 반대**다. Clawd는 위젯 자리에서 웅크렸다가 **위로** 튀어나와 작업표시줄 바로 위에 착지하고, 말풍선은 Clawd 옆에 뜬다.
- 투명하고 테두리 없는 맨 위 창으로 그린다. 그 창은 활성화되지 않아서 포커스를 뺏지 않는다. Clawd와 말풍선이 아닌 부분은 클릭이 아래로 통과한다.
- 모니터가 여러 대면 마우스가 있는 화면의 아래쪽에서 튀어나온다(Mac과 같은 원칙, 제 판단). 그 화면에 작업표시줄이 없으면 화면 아래 가장자리에서 나온다.
- Windows의 "애니메이션 효과" 설정이 꺼져 있으면 Mac의 "동작 줄이기"와 똑같이 줄인다.
- 전체 화면 앱 위에도 뜬다. 다만 독점 전체 화면 게임 위에는 뜨지 않을 수 있다. 이건 받아들인다.

### 5.3 세션으로 이동, 보고 있는 세션은 조용히

원칙은 Mac 문서 §5.4와 같다. 확실할 때만 조용히 하고, 모호하면 알린다. 이동은 사용자가 Clawd나 메뉴를 누른 순간에 하므로, Windows의 "다른 앱 창을 앞으로 가져오기" 제한에 걸리지 않는다.

| 실행 위치 | 판별 근거 (검증 필요, §8) | 이동 | "보고 있음" 판정 |
|---|---|---|---|
| Windows Terminal | 프로세스 조상에 `WindowsTerminal.exe`, `WT_SESSION` | 그 세션이 있는 창을 앞으로. 정확한 탭은 UI Automation으로 확인될 때만 선택 | 그 탭이 선택돼 있음을 확인할 수 있을 때만. 아니면 알린다 |
| 기본 콘솔 창 (conhost) | 프로세스의 콘솔 창 | 그 창을 앞으로 | 그 창이 맨 앞일 때 |
| VS Code | `TERM_PROGRAM=vscode`, `cwd` | 그 폴더(없으면 가장 가까운 상위 폴더)를 연 창을 앞으로 | 알림은 항상 띄우고, 뜬 뒤 그 창에서 입력이 있으면 거둔다(2026-12-27) |
| WSL 세션 | hook이 WSL에서 옴(§6.3) | 그 WSL 세션을 띄운 터미널 창을 앞으로 | 조용히 하지 않는다 |
| Claude 데스크톱 앱 | `CLAUDE_CODE_ENTRYPOINT=claude-desktop`(또는 `claude-desktop-3p`) | 앱 창을 앞으로 하고 그 대화를 연다. 창이 없으면 앱을 다시 실행(2026-12-28) | VS Code와 같되, 창 제목에 그 대화가 보일 때만 거둔다(2026-12-28) |
| 기타 (JetBrains 등) | 프로세스 조상 | 그 앱을 앞으로 | 조용히 하지 않는다 |

### 5.4 화면 공유 중에는 조용히

- Windows에는 "지금 화면을 캡처하는 중인지" 알려주는 공개 API가 없다.
- 대신 공개 API로 알 수 있는 두 가지 상태에서 Mac의 "화면 공유 중"과 같은 규칙으로 조용히 한다(Mac 문서 §5.5.1). 설정 항목과 기본값도 같다.
  - 화면 복제 중: Win+P의 "복제"로, Mac의 미러링에 해당한다. `QueryDisplayConfig`로 감지한다.
  - 프레젠테이션 모드: `SHQueryUserNotificationState`의 `QUNS_PRESENTATION_MODE`로 감지한다.
- **넣지 않는 것 (builder 검토 반영, 제 판단):**
  - 방해 금지(집중 지원): 공개 API가 없다. Mac에서 집중 모드를 뺀 것과 같은 이유다.
  - `QUNS_BUSY`: 전체 화면 동영상에서도 켜져서, "유튜브를 보다가 알림을 받는" 성공 기준과 충돌한다.
- 회의 앱의 화면 공유만으로는 감지되지 않는다. 설정 화면의 설명에 그렇게 적는다.

### 5.5 소리

- 10종 그대로, 기본값은 옹알이(babble). Windows용 파일은 `tools/sounds`가 만드는 WAV를 쓴다. 지금은 WAV가 임시 폴더에만 생기고 앱에는 CAF만 들어 있으므로, WAV도 저장소에 넣거나 빌드 때 만들게 한다.
- 지연 없이 재생한다. 알림 순간에 처음 로딩하느라 늦지 않게 미리 읽어 둔다.

### 5.6 첫 실행, 설정, 제거

- **첫 실행:**
  1. Claude Code가 있는 환경을 찾아 보여준다. Windows의 `%USERPROFILE%\.claude`와, `claude`가 설치된 각 WSL 배포판이다.
  2. 사용자가 고른 환경에 hook과 사용량 status line을 설치한다. 동의, 백업, 추가만 하는 규칙은 Mac 문서 §6.4와 같다.
  3. 소리 고르기.
  4. 테스트 알림.
  5. "로그인할 때 실행"을 묻는다.
  - Windows 11이면 "트레이 아이콘을 꺼내 두려면 설정 → 개인 설정 → 작업 표시줄"이라는 한 줄 안내를 넣는다.
- **설정:** Mac에 지금 실제로 있는 설정을 기준으로 한다. Mac 문서에 없는 전역 단축키와 Claude 설정 폴더 지정(`CLAUDE_CONFIG_DIR`)도 포함된다. 탭 구성(일반, 알림, 사용량, 소리, 정보)도 그대로 쓴다.
  - 사용량 탭에 "작업표시줄 스타일: 자세히 / 간단히"를 더한다.
  - 일반 탭에 "설치된 환경(Windows, WSL 배포판별)" 목록을 더한다.
  - 정보 탭에 버전을 보여준다.
  - 단축키는 Windows에 맞는 조합(예: Ctrl+Alt+J)으로 바꾼다.
- **제거:** 두 가지 길이 있다.
  - 앱 안의 "Pinch 제거…".
  - Windows "설치된 앱"에서 제거.
  - 어느 쪽이든 설치했던 모든 환경에서 우리 hook과 status line을 지우고, 원래 status line을 되살린다(Mac 문서 §5.11). 그다음 데이터 폴더와 로그인 실행 등록을 지운다.

### 5.7 사용량

- 데이터는 Mac과 같다. Claude Code가 status line 명령에 넘겨주는 `rate_limits`만 쓰고, 로그인 정보는 읽지 않는다.
- 도우미의 `statusline` 모드, 읽은 값 합치기, 기준치 점프, 리셋 알림 모두 Mac 문서 §5.11 그대로다.
- `/usage` 새로고침(2026-12-04 추가)도 Mac 문서 §5.11 그대로다. 규칙, 명령 인자, 결과 판정, 상태 파일 위치는 Pinch.Core에 이미 있고 공유 벡터로 Mac과 맞춘다. 메뉴와 설정, 잠금과 입력 없음 감지는 Plan 4에서 붙인다.
  - Windows에서 claude 찾기: 기본 설치(`%USERPROFILE%\.local\bin\claude.exe`), npm(`%APPDATA%\npm\claude.cmd`), PATH 순서다. Plan 4가 프로브 결과로 확정한다.
  - `claude.cmd`(npm 설치)는 cmd가 인자의 따옴표를 다시 해석하므로, `--settings` JSON은 파일로 넘긴다(실행기의 `settingsFile`).
- **Windows에서 다른 점:** Claude Code는 status line 명령을 Git Bash가 있으면 Git Bash로, 없으면 PowerShell로 실행한다. 그래서 우리 명령은 두 셸 모두에서 돌아가야 한다.
  - 경로는 슬래시로 쓴다.
  - 사용자 이름에 공백이나 한글이 있어도 돼야 한다.
  - 원래 status line을 이어 실행할 때도 Claude Code와 같은 셸로 돌린다. WSL에서는 원래 status line이 Linux 명령이므로, 이어 실행할 Linux 쪽 감싸개가 필요하다(설계는 builder).
  - 구체적인 명령 모양은 §8에서 실제로 확인하고 정한다.
- **계정은 하나로 본다 (builder 검토 반영, 제 판단):** Windows와 WSL 배포판 여러 곳에 설치해도 모두 같은 Claude 계정이라고 보고, Mac처럼 하나의 사용량으로 합친다. `rate_limits`에는 계정을 구분할 정보가 없다. 환경마다 다른 계정을 쓰면 숫자가 섞일 수 있고, 이건 알려진 한계로 README에 적는다.

### 5.8 업데이트

- Mac과 **같은 피드(appcast.xml)** 에 Windows 항목을 `sparkle:os="windows"`로 넣는다.
  - Mac의 Sparkle은 macOS가 아닌 항목을 건너뛴다. Sparkle 2.10.1 소스의 `SUAppcastDriver`에서 확인했다.
- Windows 항목도 Mac과 같은 EdDSA 키(`SPARKLE_PRIVATE_KEY`)로 서명한다. Windows 업데이터는 `Config/app.env`의 공개키로 확인한다. 키와 피드 주소를 바꾸면 안 되는 규칙은 Mac 문서 §5.10과 같다.
- 조용할 때 설치하는 규칙, 메뉴의 "재시작해서 업데이트", 업데이트 후 확인 안 한 알림 되살리기도 Mac과 같다.
- 설치 파일은 조용히(창 없이) 덮어쓰기 설치가 되어야 한다.

## 6. 구조와 제약

### 6.1 구성

- **위치:** 저장소의 `windows/` 아래.
- **Windows 앱:** C#, .NET 10(LTS), WPF.
  - 위젯, 알림 창, 메뉴, 설정, 첫 실행, 업데이트를 맡는다.
  - .NET을 따로 설치하지 않아도 되게 런타임을 포함해서 배포한다(self-contained, x64).
- **hook 도우미 `notifier-hook.exe`:** NativeAOT로 빌드한 작은 실행 파일이다.
  - Mac 도우미와 같은 두 가지 모드(hook 이벤트, `statusline [이전 명령]`)를 같은 입력과 출력으로 처리한다.
  - 수십 ms 안에 끝나고, 무슨 일이 있어도 exit 0으로 끝난다(Mac 문서 §6.2).
- **데이터 폴더:** `%LOCALAPPDATA%\Pinch\`. 구조는 Mac과 같다: `events/`, `state.json`, `usage.json`, `statusline.json`, `bin\notifier-hook.exe`.
  - 도우미는 앱을 업데이트하거나 옮겨도 경로가 바뀌지 않게 이 폴더로 복사해 둔다.
- **설치 위치:** 사용자 폴더(`%LOCALAPPDATA%\Programs\Pinch\`). 관리자 권한이 필요 없다.

### 6.2 hook과 앱 사이의 약속

- Mac 문서 §6.2에서 "Windows용에서도 다시 쓴다"고 정한 그대로다. 이벤트 JSON 형식과 이벤트 폴더 방식이 같다.
- Windows에서 필요한 환경 정보(프로세스 조상, `WT_SESSION`, `TERM_PROGRAM`, WSL 여부와 배포판 이름, WSL 쪽 claude PID)는 기존 형식에 필드를 더해 담는다. Mac은 모르는 필드를 무시한다.

### 6.3 hook과 status line 설치

- **Windows에서 바로 돌리는 Claude Code:** hook은 exec 형식(`command` = 도우미 경로, `args` 사용)으로 건다. 셸을 거치지 않으니 경로의 공백, 한글, 따옴표 문제가 없다. 모든 항목에 `async: true`를 건다. 이벤트 목록은 Mac 문서 §6.3과 같다.
- **WSL:** 각 배포판의 `~/.claude/settings.json`에 건다. 명령은 `/mnt/c/...`의 같은 Windows 도우미를 부른다. WSL은 Windows 실행 파일을 바로 실행할 수 있다. 다만 Linux 쪽 정보(claude PID, 배포판 이름)는 셸 형식으로 환경 변수에 담아 넘긴다. WSL의 Windows 실행 연동이 꺼져 있으면 그 배포판은 설치하지 않고 이유를 보여준다.
- **우리 항목 알아보기:** 도우미 경로로 알아본다(Mac과 같다).
- **settings.json 다루기:** Mac 문서 §6.4 그대로다. 그 밖에:
  - WSL 파일은 `\\wsl.localhost\<배포판>\...` 경로로 읽고 쓴다.
  - 파일의 줄바꿈(CRLF/LF)과 키 순서를 그대로 지킨다.
  - UTF-8로 쓰고 BOM을 붙이지 않는다.

### 6.4 세션 프로세스 추적

- **Windows 세션:** hook 도우미의 조상 프로세스에서 `claude.exe`를 찾는다. 앱은 그 PID가 살아 있는지 보고 세션 종료를 감지한다(Mac과 같은 역할).
- **WSL 세션:** 넘겨받은 Linux PID와 배포판으로 확인한다. 확인이 비싸면 `SessionEnd`와 시간 제한으로 대신한다. builder가 정한다.

### 6.5 같은 규칙을 두 벌로 지키기 (공유 테스트 예제)

- 규칙의 "입력 → 기대 결과"를 `testdata/` 아래 JSON 예제로 만든다. **Swift 테스트와 C# 테스트가 같은 파일을 읽는다.** 한쪽 규칙만 바꾸면 다른 쪽 테스트가 깨진다.
- 예제로 묶을 규칙:
  - hook 입력 → 이벤트(`HookPayload`)
  - 이벤트 순서 → 알림 명령(`AttentionCenter`)
  - Clawd 기분 고르기
  - 사용량 읽기, 합치기, 표시(`Usage`)
  - 기준치와 리셋 알림(`UsageMonitor`)
  - status line 문구와 합치기
  - settings.json에 hook과 status line 설치·제거(키 순서 보존 포함)
- 지금 있는 Swift 테스트 중 이 규칙들에 해당하는 것을 예제 파일로 옮기는 일도 포함한다.
- hook과 status line 명령 문자열은 OS마다 다르다. 그래서 settings.json 예제는 같은 입력에 대해 Mac용 기대 결과와 Windows용 기대 결과를 따로 둔다.

### 6.6 같이 쓰는 자원

- 화면 문구: `Resources/{en,ko}.lproj/Localizable.strings`를 Windows도 그대로 읽는다(단일 원본). Windows에만 있는 문구도 이 파일에 넣는다.
- 캐릭터: `Resources/Skins/clawd/skin.json`. 스킨 한 폴더 원칙(Mac 문서 §5.8)도 그대로다.
- 소리: `tools/sounds`가 렌더링한 WAV.
- 버전: `Config/app.env`의 `VERSION` 하나.

### 6.7 배포

- **CI:** `windows-latest`에서 C# 테스트, 빌드, 설치 파일 만들기(서명 없음)를 매 push마다 한다. Mac CI처럼 앱을 한 번 실행해 보는 검사도 넣는다.
- **릴리스:** 버전을 올려 master에 합치면 Windows 작업도 같이 돈다.
  1. 테스트
  2. 빌드
  3. 설치 파일 만들기
  4. Authenticode 서명(설정이 있을 때만)
  5. EdDSA 업데이트 서명
  6. appcast.xml에 Windows 항목 넣기
  - 피드 자체도 서명된다(`SURequireSignedFeed`). 그래서 Windows 항목은 피드에 서명하기 전에 넣어야 한다. Windows 작업은 설치 파일과 그 EdDSA 서명을 넘기기만 하고, 피드는 macOS 작업이 한 번에 만들어 서명한다.
  - 릴리스에는 DMG, Windows 설치 파일, 각각의 sha256, appcast.xml 하나가 올라간다.
- **언제부터 같이 나가나:** Windows 버전이 §8 검증과 사용자 확인을 통과한 첫 버전부터다. 그 전에는 CI에서 빌드만 한다. Mac 릴리스는 이와 상관없이 계속 낼 수 있다.
- **최소 사양:** Windows 10 1809 이상과 Windows 11(Claude Code의 최소 사양과 같다), x64. ARM64 PC는 에뮬레이션으로 돈다.
- **README:** Windows 설치, SmartScreen 경고 넘기는 법, WSL 안내.

## 7. builder에게 맡기는 것

- 프로젝트 구조, 테스트 프레임워크, 공유 예제 파일의 형식.
- 위젯을 작업표시줄에 붙이는 구체적인 방법과, 위치 계산 및 겹침 처리.
- 업데이트 라이브러리. NetSparkleUpdater나 WinSparkle 중에서 고른다. 조건은 Sparkle 형식 피드와 EdDSA 확인이다.
- 설치 파일 도구. Inno Setup 같은 사용자 단위 설치 도구 중에서 고른다. 조건은 관리자 권한 없음, 조용한 덮어쓰기, 제거할 때 hook 정리다.
- 알림 창 그리기 방식과 애니메이션 세부값. 기준은 Mac 앱의 실제 동작이다.
- 소리 재생 방식.
- Windows Terminal 탭을 UI Automation으로 찾는 일을 어디까지 할지.
- WSL 세션 생존 확인 방법.

## 8. 먼저 확인할 것 (사용자의 Windows PC에서)

구현 첫 단계에서 확인용 스크립트(PowerShell)를 만든다. 사용자가 Windows PC에서 한 번 돌리고, 결과 파일을 붙여 주면 그 결과로 세부를 정한다.

1. Windows에서 바로 돌리는 Claude Code의 hook 안에서, 도우미의 조상 프로세스 사슬과 환경 변수는 실제로 무엇인가? Windows Terminal, 기본 콘솔, VS Code에서 각각 확인한다(`WT_SESSION`, `TERM_PROGRAM`, 비대화형 구분용 `CLAUDE_CODE_ENTRYPOINT`).
2. exec 형식 hook이 사용자 경로에 공백이나 한글이 있어도 도는가?
3. status line 명령이 Git Bash와 PowerShell에서 각각 어떤 모양이어야 도는가? `~` 경로를 쓸 수 있는가?
4. WSL에서 `/mnt/c/.../notifier-hook.exe`를 hook으로 부를 수 있는가? 걸리는 시간은 얼마인가? Linux PID를 환경 변수로 넘길 수 있는가?
5. 사용자의 Windows 버전에서 위젯을 작업표시줄에 붙일 수 있는가? 탐색기를 재시작하면 어떻게 되는가?
6. Windows Terminal이 UI Automation으로 탭 이름과 선택된 탭을 알려주는가? 그 정보로 세션을 구분할 수 있는가?
7. `PermissionRequest`, `Stop`의 `background_tasks`처럼 Mac 문서 §8에서 확인한 것이 Windows에서도 같은가?

### 8.1 §8 결과 (2026-12-07)

**확인한 PC:** Windows 11 Pro 26H2(빌드 26300), x64. Claude Code 2.1.337(기본 설치, `C:\Users\<user>\.local\bin\claude.exe`). Git for Windows 있음. Windows Terminal 1.25. WSL2 Ubuntu-22.04. 모니터 하나, 2560×1440, 100%. 작업표시줄 가운데 정렬(기본값). **Smart App Control 꺼짐**: 서명 없는 개발 빌드가 이 PC에서 막히지 않는다.

**어디서 돌렸나:** Windows Terminal(PowerShell 탭), VS Code 터미널, WSL(Windows Terminal의 Ubuntu 탭). 기본 콘솔 창(conhost)은 돌리지 않았다. Windows 11에서 기본 터미널이 Windows Terminal이라 드물다. conhost는 §5.3 표대로 만들되, 판별이 모호하면 알린다.

1. **조상 사슬과 환경 변수**
   - Windows Terminal: `hook ← claude.exe ← powershell.exe ← WindowsTerminal.exe ← explorer.exe`. `WT_SESSION`, `WT_PROFILE_ID`가 있다. `TERM_PROGRAM`은 없다.
   - VS Code: `hook ← claude.exe ← powershell.exe ← Code.exe ← Code.exe`. `TERM_PROGRAM=vscode`가 있고 `WT_SESSION`은 없다.
   - 둘 다 `CLAUDE_PID`(=조상의 claude.exe PID), `CLAUDE_PROJECT_DIR`, `CLAUDE_CODE_ENTRYPOINT=cli`가 있다. 셸 형식 hook에서는 `CLAUDE_PROJECT_DIR`이 `C:/Users/<user>`처럼 슬래시로 바뀐다.
   - 셸 형식 hook과 status line은 `claude.exe → Git\bin\bash.exe → Git\usr\bin\bash.exe → 명령` 순서로 돈다. 그래서 claude.exe는 바로 위가 아니라 두 단계 위에 있다.
   - Windows Terminal 창이 여러 개여도 `WindowsTerminal.exe`는 프로세스 하나다(창 셋이 같은 PID). **조상 PID만으로는 창을 고를 수 없다.**
   - **정한 것:** 세션 PID는 `CLAUDE_PID`를 먼저 쓰고, 없으면 조상에서 `claude.exe`를 찾는다. 실행 위치는 `WT_SESSION` → Windows Terminal, `TERM_PROGRAM=vscode` → VS Code, 그 밖에는 조상 프로세스 이름으로 가린다.
   - **바뀜(2026-12-27):** Windows Terminal에서 `code .`로 연 VS Code는 그 탭의 `WT_SESSION`을 자기 터미널에 물려준다. 그래서 `TERM_PROGRAM=vscode`를 `WT_SESSION`보다 먼저 본다.
2. **exec 형식과 공백·한글 경로:** 된다. `C:/.../pinch probe 홍 길동/probe-exec.exe`(슬래시 경로, `args: []`)를 Pinch와 똑같이 걸었더니, 모든 이벤트에서 stdin을 다 받고 돌았다. `async: true`도 정상이다.
   - **정한 것:** §6.3대로 exec 형식으로 건다.
3. **status line 명령 모양:** 이 PC에서는 Claude Code가 status line을 Git Bash(`bash -c`)로 돌렸다. `~`는 bash가 `C:/Users/<user>`로 풀었다. PowerShell도 `~/...`로 시작하는 실행 파일 경로를 풀어서 실행한다(따로 확인).
   - **정한 것:** status line 명령은 `~/AppData/Local/Pinch/bin/notifier-hook.exe statusline`으로 쓴다. 두 셸 모두에서 돌고, 사용자 이름의 공백·한글 때문에 따옴표를 쓸 일이 없다. 원래 status line을 이어 실행하는 인자 모양은 Plan 4에서 정한다.
   - Git Bash가 없는 PC에서 Claude Code가 PowerShell로 돌리는 경우는 이 PC에서 확인하지 못했다. Plan 4에서 테스트 사본으로 확인한다.
4. **WSL:** `/mnt/c/.../powershell.exe`를 hook으로 부를 수 있다. 이벤트가 빠짐없이 왔다.
   - 시간: hook이 시작돼서 Windows 쪽 스크립트가 돌기까지 1.2~2.5초. 이 중 1초가량은 PowerShell 자체의 시작 시간이다. NativeAOT 도우미는 0.5초 안쪽일 것으로 본다.
   - `PINCH_WSL_DISTRO`, `PINCH_WSL_PID`를 `WSLENV`로 넘기면 Windows 쪽에 도착한다. `WT_SESSION`도 같이 넘어온다. `CLAUDE_PID`는 넘어오지 않는다(WSLENV에 없다).
   - **정한 것:** §6.3대로 셸 형식으로 Linux 정보(배포판, `$PPID`)를 `WSLENV`로 실어 Windows 도우미를 부른다.
5. **위젯 붙이기, 탐색기 재시작:** 확인 스크립트로는 재지 않았다. Plan 2 첫 작업에서 실제로 붙여 보고 정한다. 붙지 않으면 §5.1대로 같은 자리에 맨 위 창으로 띄운다.
6. **Windows Terminal 탭:** UI Automation으로 창마다 탭 제목과 선택 여부를 읽을 수 있다.
   - 다만 탭 제목은 Claude Code가 바꾼다(`✳ Claude Code`, 작업 중이면 스피너와 작업 이름). 아무것도 안 띄운 탭은 `Windows PowerShell`처럼 서로 같다. `WT_SESSION`은 UI Automation에 나오지 않는다.
   - **정한 것:** 탭 제목만으로 세션을 확실히 가릴 수 없다. "보고 있음"으로 조용히 하는 것은, 맨 앞 창의 선택된 탭이 그 세션이라고 확실할 때만 한다. 예를 들어 열린 Claude Code 세션이 하나뿐일 때다. 나머지는 알린다(§5.3 원칙). 이동은 제목이 하나만 맞으면 그 탭을 고르고, 아니면 Windows Terminal 창만 앞으로 가져온다.
7. **Mac에서 확인한 것과 같은가:**
   - `Stop`에 `background_tasks`, `session_crons`가 있다(이번에는 둘 다 빈 배열). Mac과 같다.
   - `Notification`의 `notification_type`으로 `idle_prompt`, `auth_success`가 왔다. Pinch.Core가 이미 다룬다.
   - `PermissionRequest`: 처음 세 세션은 권한 모드가 `auto`라 권한을 묻지 않았다. 그래서 `--permission-mode default`로 한 번 더 돌렸다(Windows Terminal, 파일을 만드는 PowerShell 명령). 권한 창이 뜨는 순간 `PermissionRequest`(`tool_name`, `tool_input`, `permission_suggestions`)가 왔다. 약 6초 뒤에는 `Notification(permission_prompt)`가 왔다. Mac과 같다. `echo`처럼 읽기만 하는 명령은 `default` 모드에서도 묻지 않는다.
   - `SessionEnd`는 믿을 수 없다. Windows Terminal에서는 빠른 exec 프로그램과 셸 형식 hook만 기록을 남겼고, 시작이 느린 PowerShell exec hook은 기록 전에 끝났다. VS Code와 WSL에서는 `SessionEnd`가 기록되지 않았다. 세션을 닫은 방식이 달랐을 수도 있다. 세션 종료는 §6.4대로 PID 생존으로 판단한다. WSL은 Linux PID 확인과 시간 제한으로 판단한다.

## 9. 제가 정한 것 (사용자 확인용)

- .NET 10과 WPF, 런타임 포함 배포(x64). ARM64 전용 빌드는 나중에.
- 최소 Windows 10 1809.
- 작업표시줄 스타일의 기본값은 "자세히"(A).
- 트레이 아이콘도 둔다(위젯이 안 보일 때 들어가는 길).
- 여러 모니터에서는 마우스가 있는 화면 아래쪽에서 튀어나온다.
- 화면 공유 감지는 Windows의 프레젠테이션 모드·방해 금지 상태로 대신한다.
- 문구, 스킨, 소리, 버전은 Mac과 같은 파일을 단일 원본으로 쓴다.
- Windows 버전은 사용자 확인을 통과한 버전부터 릴리스에 넣고, 그 전에는 CI에서만 빌드한다.
- **만드는 순서:** 사용자가 Windows PC에서 일찍 확인할 수 있도록 다음 순서로 만든다.
  1. 확인 스크립트(§8)
  2. 핵심 규칙과 공유 예제, 도우미
  3. 위젯과 알림 연출
  4. 첫 실행, 설정, 제거
  5. 사용량
  6. 업데이트와 릴리스

## 10. 열린 질문

builder 검토에서 나온 질문과 처리 결과다.

**제가 정한 것** (검토 반영)
- 방해 금지는 감지하지 않는다. 공개 API가 없다(§5.4).
- 여러 환경의 사용량은 한 계정으로 보고 합친다(§5.7).
- 피드는 macOS 작업이 한 번에 서명한다(§6.7).
- settings.json 예제는 OS별 기대 결과를 둔다(§6.5).
- WAV 소리 파일을 만든다(§5.5).
- WSL status line 감싸개를 만든다(§5.7).
- 설정은 실제 Mac 앱 기준이다(§5.6).

**사용자가 답한 것**
- Smart App Control: 서명을 기다리지 않고 첫 버전을 공개한다(§3).
