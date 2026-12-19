![HackNyang SCC](docs/images/hero.png)

# HackNyang SCC — Screen Capture Center

강의 화면을 그 자리에서 멈추고, 바로 빨간펜으로 표시하고, 복사한 뒤 Esc 한 번으로 원래 화면에 돌아오는 Windows 도구입니다.
트레이에서는 공식 캐릭터 **Snap(스냅)**이 기다립니다.

- Windows 10·11 x64, 설치 없이 EXE 하나로 실행합니다. 관리자 권한이 필요 없습니다.
- 광고, 회원가입, 업로드, 사용 통계, AI, 서버 연결이 없습니다. 모든 파일은 이 PC에만 저장됩니다.
- 키보드 후킹을 쓰지 않습니다. 전역 단축키는 Windows `RegisterHotKey`만 씁니다.

**[최신 버전 내려받기](https://github.com/hacknyang-back/SCC/releases/latest)** · [0.1.0-preview.002에서 달라진 점과 시험 내용](docs/releases/0.1.0-preview.002.md) · [전체 변경 내역](CHANGELOG.md)

## 화면 둘러보기

강의 방식에 맞게 바꿀 수 있는 설정 화면입니다. 바꾼 값은 바로 적용됩니다.

### 펜·지우개·도형

펜, 지우개, 형광펜, 화살표의 색과 굵기를 정합니다. 위쪽 미리보기는 어두운 터미널과 밝은 관리 화면에서 보이는 실제 크기입니다.

<img src="docs/images/settings-pen.png" width="760" alt="펜·지우개·도형 설정 화면">

### 도구 모음

판서 중 우클릭하면 커서 옆에 뜨는 도구 모음의 배치, 크기, 투명도와 팔레트 색을 정합니다.

<img src="docs/images/settings-toolbar.png" width="760" alt="도구 모음 설정 화면">

### 번호·텍스트

클릭할 때마다 1, 2, 3으로 늘어나는 번호와 텍스트의 크기, 색, 외곽선을 정합니다.

<img src="docs/images/settings-number.png" width="760" alt="번호·텍스트 설정 화면">

### 가리기·시선 유도·확대

비밀번호를 덮는 가리기, 한곳만 밝게 남기는 스포트라이트, 한 줄 강조, 휠 확대를 조절합니다.

<img src="docs/images/settings-focus.png" width="760" alt="가리기·시선 유도·확대 설정 화면">

### 실시간 판서

화면을 멈추지 않고 그릴 때 쓰는 레이저, 사라지는 선, 클릭 강조를 정합니다.

<img src="docs/images/settings-live.png" width="760" alt="실시간 판서 설정 화면">

## 첫 실행

1. ZIP을 원하는 폴더에 풀고 `HackNyang.SCC.exe`를 실행합니다.
2. 첫 실행 안내가 뜨고, 이후에는 작업 표시줄 트레이의 Snap 아이콘으로 지냅니다.
3. **Ctrl+Shift+F2**를 누르면 마우스가 있는 모니터가 멈추고 바로 빨간펜으로 그릴 수 있습니다.
4. **Ctrl+C**로 판서 포함 이미지를 복사하고, **Esc**로 원래 화면에 돌아갑니다.

트레이 아이콘 왼쪽 클릭은 정지 판서, 오른쪽 클릭은 메뉴입니다(영역·창·모니터·전체 화면 캡처, 최근 장면, 실시간 판서, 세션, 설정, 종료).

## 정지 판서 중 키

| 동작 | 기본 키 | 동작 | 기본 키 |
|---|---|---|---|
| 끝내고 원래 화면 | Esc | 도구 모음 | 우클릭 또는 Tab |
| 복사 | Ctrl+C | 빠른 저장(PNG) | Ctrl+S |
| 실행 취소 / 다시 실행 | Ctrl+Z / Ctrl+Y | 전체 지우기 | Ctrl+Delete |
| 펜 / 형광펜 | P / H | 직선 / 화살표 | L / A |
| 사각형 / 타원 | R / E | 번호 / 텍스트 | N / T |
| 선택·이동 / 지우개 | V / X | 지우개·펜 크기 | [ / ] 또는 Shift+휠 |
| 원래 배율 | Ctrl+0 | 가리기 / 모자이크 | B / M |
| 스포트라이트 / 한 줄 강조 | F / G | 자르기 / 영역 복사 | C / Q |
| 색 1~6 | 1~6 | 번호 초기화 | Ctrl+N |
| 이전 / 다음 장면 | ← / → | 최근 장면 띠 | Ctrl+R |
| 장면 보관 | Ctrl+K | | |

- 지우개를 고르면 커서가 원으로 바뀝니다. 원에 닿은 판서가 획·도형 단위로 지워지고, 지워질 대상에는 미리 테두리가 생깁니다. 가리기와 스포트라이트는 그 위를 직접 눌렀을 때만 지워집니다.
- 커서마다 작은 도구 그림이 붙고, 화면 왼쪽 아래에 지금 고른 도구와 크기가 보입니다(설정 → 도구 모음에서 끌 수 있고 결과 이미지에는 들어가지 않습니다).
- 마우스 휠: 커서 기준 확대·축소. 휠 버튼 드래그 또는 Space+드래그: 화면 이동.
- Shift를 누르고 그리면 직선·화살표는 45° 단위, 사각형·타원은 정사각형·원이 됩니다.
- 도형 보정이 켜져 있으면 손으로 그린 직선·사각형·타원을 정리합니다. 원치 않으면 Ctrl+Z 한 번으로 손그림으로 돌아갑니다.

## 단축키 바꾸기

트레이 Snap 우클릭 → **설정** → **단축키**. 칸을 누르고 원하는 키를 누르면 됩니다. Backspace는 해제, Esc는 취소입니다.
다른 프로그램이 이미 쓰는 전역 단축키는 등록되지 않고 그 자리에서 알려 줍니다. 판서 안 단축키끼리 겹치면 저장하지 않습니다.

명령줄로도 부를 수 있습니다(바로가기, 다른 앱 버튼용). 이미 실행 중이면 실행 중인 앱에 전달됩니다.

```
HackNyang.SCC.exe --freeze | --region | --window | --virtual | --recall | --live | --settings | --sessions | --welcome | --finish | --exit
```

## 설정 파일

설정의 유일한 원본은 `%LOCALAPPDATA%\HackNyang\SCC\settings.json` 하나입니다.

- 저장은 임시 파일에 쓴 뒤 바꿔 넣는 방식이라 저장 중에 꺼져도 파일이 반쯤 남지 않습니다.
- 파일이 깨져 있으면 `settings.corrupt-<시각>.json`으로 보존하고 기본값으로 시작합니다.
- 더 새 버전 SCC가 쓴 설정이면 읽기만 하고 덮어쓰지 않습니다.
- 설정 → 아래쪽 버튼으로 기본값 복원, 내보내기, 가져오기를 할 수 있습니다. 복원·가져오기 전 설정은 `settings.before-reset-<시각>.json`, `settings.before-import-<시각>.json`으로 남습니다.

그 밖의 저장 위치:

| 무엇 | 위치 |
|---|---|
| 빠른 저장 PNG | `사진\HackNyang SCC` (설정에서 변경) |
| 원본(판서 없음) 저장 | 위 폴더의 `원본(공유 금지)` 하위 폴더 |
| 강의 세션 프로젝트 | `문서\HackNyang SCC\Projects` |
| 로그 | `%LOCALAPPDATA%\HackNyang\SCC\logs\scc.log` |

최근 장면(Recall)은 메모리에만 둡니다. 보고 있지 않은 장면은 화질 손실 없이 압축해 둡니다. 기본 12장, 128MB 상한이며 종료하면 지웁니다.

## 강의 세션과 학생용 내보내기

트레이 메뉴 → **세션 시작**을 누르면 판서한 화면만 장면으로 기록됩니다(모든 클릭을 자동 캡처하지 않습니다).
**세션 관리**에서 장면마다 제목·설명·명령어·강사 메모를 적고, 순서를 바꾸고, 제외할 장면을 고릅니다.

**학생용 내보내기**는 항상 새 폴더에 `README.md`, `index.html`(오프라인 단계별 보기), `images\`를 만듭니다.
학생용 결과에는 강사 메모, 가리기 전 원본, 편집용 JSON, 개인 경로가 들어가지 않습니다. 가리기는 모든 이미지에 확정 적용됩니다.
모자이크는 글자 크기에 따라 읽힐 수 있으니 비밀번호·개인정보에는 **가리기(B)**를 쓰세요.

## 이전 빌드로 되돌리기

빌드마다 `artifacts\<버전>\` 폴더가 따로 남고 덮어쓰지 않습니다.

1. 트레이 Snap 우클릭 → **종료**(또는 `HackNyang.SCC.exe --exit`).
2. 되돌릴 버전 폴더의 ZIP을 풀거나 그 폴더의 `HackNyang.SCC.exe`를 실행합니다.
3. 설정이 문제라면 설정 → 정보·복구 → **지금 설정 백업**으로 남긴 사본이나 `settings.*.json` 사본을 `settings.json` 이름으로 바꿔 넣습니다.
4. 새 버전이 설정 스키마를 올렸다면 이전 버전은 그 설정을 읽기만 하고 덮어쓰지 않습니다. 마이그레이션 직전 사본은 `settings.v<번호>-backup-<시각>.json`입니다.

각 ZIP과 EXE의 SHA-256은 같은 폴더의 `SHA256SUMS.txt`에 있습니다.

```powershell
Get-FileHash .\HackNyang.SCC-0.1.0-preview.002-win-x64.zip -Algorithm SHA256
```

## 빌드

.NET 10 SDK가 필요합니다.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

자동 테스트를 돌린 뒤 `artifacts\<버전>\`에 ZIP, EXE, `SHA256SUMS.txt`를 만듭니다. 버전은 `Directory.Build.props`의 `SccVersion`이고, 같은 버전 폴더가 있으면 멈춥니다.
개발 중 실행은 `dotnet run --project src\HackNyang.SCC`, 테스트만은 `dotnet test SCC.slnx`입니다.
