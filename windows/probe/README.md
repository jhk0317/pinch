# Pinch probe (Windows)

Windows용 Pinch를 실제 환경에 맞춰 만들기 위한 확인용 스크립트예요. Claude Code가 훅과 status line을 이 PC에서 어떻게 실행하는지 기록해요.

**설정을 바꾸지 않아요.** 스크립트는 Claude Code 설정(`settings.json`)을 건드리지 않아요. Claude Code를 `claude --settings <파일>`로 실행하면 그 세션에서만 확인용 훅이 붙어요.

## 순서

1. 이 폴더의 `pinch-probe.ps1`을 Windows PC에 내려받아요.
   - GitHub 저장소에서 `windows/probe/pinch-probe.ps1`을 열고 **Raw → 다른 이름으로 저장**하면 돼요.
2. 내려받은 폴더에서 PowerShell을 열고 준비 명령을 실행해요.
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\pinch-probe.ps1 setup
   ```
   그러면 아래 단계에서 쓸 `claude --settings ...` 명령이 화면에 출력돼요.
   - 임시 폴더 안에 이름에 공백과 한글이 들어간 폴더(`pinch probe 홍 길동`)를 만들고, 그 안에 작은 확인용 프로그램을 만들어 둬요. Pinch가 실제로 훅을 거는 방식이 그런 경로에서도 도는지 보려는 거예요.
   - 꼭 `powershell`(Windows PowerShell)로 실행해 주세요. PowerShell 7(`pwsh`)로 실행하면 이 확인용 프로그램을 만들지 못해 경고가 떠요.
3. **Windows Terminal**의 PowerShell 탭에서 출력된 명령으로 Claude Code를 실행해요.
   - "셸에서 echo hi 실행해 줘"라고 보내요.
   - 권한을 물으면 한 번 허용해요.
   - 끝날 때까지 기다려요.
   - Windows Terminal에 탭을 하나 더 열어 두고 `/exit`로 나와요.
   - Claude Code 아래쪽에 `pinch-probe: status line OK`가 보이면 status line도 잘 돌고 있는 거예요.
4. **VS Code 터미널**에서도 같은 명령으로 3번과 똑같이 해요.
5. WSL 안에서도 Claude Code를 쓴다면, WSL 터미널에서 출력된 WSL용 명령으로 3번과 똑같이 해요.
6. 보고서를 만들어요.
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\pinch-probe.ps1 report
   ```
   바탕 화면에 생긴 `pinch-probe-report.txt`를 Claude에게 보내 주세요.
7. 다 끝나면 임시 파일을 지워요.
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\pinch-probe.ps1 clean
   ```

## 보고서에 들어가는 것

- **Windows 정보**: 버전, 작업표시줄 정렬, Smart App Control 상태, 화면 배율과 모니터 구성, 사용자 폴더 경로.
- **도구**: Git Bash, Claude Code, Windows Terminal, WSL 배포판의 버전과 위치.
- **Windows Terminal**: 창과 탭 제목, 어느 탭이 선택돼 있는지.
- **도구 위치**: `where git`, `where bash`, `where claude`의 결과.
- **훅 호출마다**:
  - 어떤 프로그램이 훅을 실행했는지(프로세스 사슬). claude, node, 셸, 터미널 프로세스는 명령줄 앞 160자도 들어가요.
  - 터미널 관련 환경 변수의 값(`CLAUDE_PID`, `CLAUDE_PROJECT_DIR`, `WT_SESSION`, `TERM_PROGRAM` 등). 다른 환경 변수는 이름만 들어가고 값은 들어가지 않아요.
  - Claude Code가 넘긴 데이터의 형태: 키 이름, 세션 ID, 작업 폴더, 프롬프트 앞 60자, 백그라운드 작업과 반복 실행 목록.
  - 도구 입력이나 결과 같은 내용은 넣지 않아요.
  - WSL에서는 훅이 Windows 쪽에 도착하기까지 걸린 시간도 기록해요.

보내기 전에 한 번 읽어 보시고, 빼고 싶은 부분은 지우고 보내 주셔도 돼요.
