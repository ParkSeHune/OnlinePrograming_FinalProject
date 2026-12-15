# OnlinePrograming_FinalProject

## 스카이코트 3D 배구

두 플레이어가 겨루는 **3점 선승제** 배구 게임입니다. 혼자 연습할 때는 Unity만 필요합니다. 온라인 대전은 서버 담당자 한 명이 Redis와 C++ IOCP 서버를 켜고, 두 플레이어가 Unity 클라이언트로 같은 서버에 접속합니다.

| 하고 싶은 일 | 준비할 것 |
| --- | --- |
| 혼자 연습하기 | Unity에서 `MainMenu` 실행 → **배구 연습** |
| 친구가 연 서버에 참가하기 | 서버 주소를 받아 [3단계](#3-unity-클라이언트-실행)부터 진행 |
| 직접 서버 열기 | 서버 PC에서 **1~2단계**를 진행한 뒤 두 플레이어 모두 **3단계**부터 진행 |
| 한 PC에서 온라인 테스트하기 | 서버 1개와 클라이언트 2개를 실행하고 서로 다른 계정으로 로그인 |

## 게임 실행 방법

**실행 순서**　Redis 시작 → IOCP 서버 실행 → Unity 회원가입 또는 로그인 → 매칭 → 경기 결과 확인

### 1. 서버 PC에서 Redis 실행

Windows에서는 [Memurai for Redis Developer Edition](https://www.memurai.com/get-memurai)을 사용할 수 있습니다. [설치 과정](https://docs.memurai.com/en/installation)에서 Windows 서비스로 등록하고 포트를 `6379`로 설정합니다. 같은 PC에 Redis가 이미 실행 중이면 기존 개발용 인스턴스를 사용해도 됩니다.

서버 PC의 **PowerShell**에서 서비스 상태를 확인합니다. `Stopped`라면 관리자 권한 PowerShell에서 `Start-Service -Name Memurai`를 실행합니다.

```powershell
Get-Service -Name Memurai
```

`Running` 상태가 되면 아래 명령으로 Redis 명령창을 엽니다. Memurai를 기본 경로에 설치한 경우의 예시입니다.

```powershell
& "C:\Program Files\Memurai\memurai-cli.exe" -h 127.0.0.1 -p 6379
```

이미 `redis-cli`를 사용 중이라면 `redis-cli -h 127.0.0.1 -p 6379`로 접속해도 됩니다. 명령창에서 `PING`을 입력해 `PONG`이 돌아오면 다음 단계로 넘어갑니다.

> 게임 서버는 같은 PC의 `127.0.0.1:6379`에 접속합니다. 현재 코드는 Redis 인증 없이 기본 DB 0을 사용합니다. 실습 전용 인스턴스를 사용하고 Redis 포트는 외부에 공개하지 마세요.

서버 연결 확인을 마쳤다면 `exit`로 Redis 명령창을 닫아도 됩니다. Redis 서비스는 계속 실행됩니다. 계정은 게임 안에서 만듭니다.

### 2. Visual Studio에서 IOCP 서버 실행

1. 서버 PC에 **Visual Studio 2026**의 **C++를 사용한 데스크톱 개발** 워크로드, MSVC `v145` 도구 집합과 Windows SDK를 설치합니다. Redis 연결용 hiredis 소스는 저장소에 포함되어 있습니다.
2. [Server/IOCPServer_FinalProject.slnx](Server/IOCPServer_FinalProject.slnx)를 열고 상단 구성을 **Debug / x64**로 선택합니다.
3. **Ctrl + Shift + B**로 솔루션을 빌드한 뒤 **F5**로 실행합니다. 서버 콘솔에 `Commands: finish <match-id> <winner-id>, quit`이 나오면 접속할 수 있습니다. 경기 중에는 이 창을 열어 두세요.

기본 게임 포트는 TCP `11021`입니다. 포트를 바꿔야 한다면 F5로 실행한 서버를 먼저 종료한 뒤 저장소 루트의 PowerShell에서 **게임 포트, Redis 포트** 순서로 지정합니다. 게임 포트를 변경했다면 두 플레이어 모두 로그인 화면에 변경한 포트를 입력합니다. 아래는 기본값으로 실행하는 예시입니다.

```powershell
.\Server\x64\Debug\IOCPServer_FinalProject.exe 11021 6379
```

### 3. Unity 클라이언트 실행

1. Unity Hub에서 저장소 루트(`Assets`, `Packages`, `ProjectSettings`가 함께 있는 폴더)를 추가하고 **Unity 6000.3.23f1**로 엽니다.
2. [Assets/Scene/MainMenu.unity](Assets/Scene/MainMenu.unity)를 열고 **Play**를 누릅니다. [Game.unity](Assets/Scene/Game.unity)만 열고 Play를 누르면 바로 연습 경기가 시작됩니다.
3. 혼자 플레이하려면 **배구 연습**을 선택합니다. 온라인 대전을 하려면 아래에서 게임 서버 주소를 확인합니다.

| 클라이언트 위치 | 회원가입·로그인 화면의 서버 주소 |
| --- | --- |
| 게임 서버와 같은 PC | `127.0.0.1:11021` |
| 같은 네트워크의 다른 PC | 서버 PC에서 `ipconfig`로 확인한 현재 Wi-Fi 또는 이더넷의 IPv4 주소와 게임 포트. 예를 들어 `192.168.0.25:11021` |

### 4. 회원가입과 로그인

- **첫 접속**이라면 메인 메뉴에서 **회원가입**을 누릅니다. 게임 서버 주소, 아이디, 비밀번호, 비밀번호 확인을 입력하고 **가입하고 광장 입장**을 누르면 계정이 생성되고 바로 광장으로 이동합니다.
- **가입한 적이 있다면** **온라인 대전**에서 같은 서버 주소와 계정 정보를 입력한 뒤 **로그인**을 누릅니다. 기존 Redis 실습 계정도 그대로 사용할 수 있습니다.
- **이미 사용 중인 아이디**가 표시되면 다른 이름으로 가입하거나 창 아래의 **로그인**을 누릅니다. 두 창을 오갈 때 서버 주소와 아이디는 유지하고 비밀번호는 지웁니다.

아이디와 비밀번호는 각각 UTF-8 기준 1~32바이트입니다. 한글 음절 한 글자는 보통 3바이트입니다. 공백만 입력하거나 아이디를 `volley:`로 시작할 수 없습니다. **Tab**으로 다음 칸으로 이동하고 마지막 칸에서 **Enter**로 제출할 수 있습니다.

> 새 계정의 비밀번호는 서버가 개별 솔트와 함께 해시로 저장합니다. 현재 게임의 TCP 연결에는 TLS가 적용되지 않았으므로 신뢰할 수 있는 실습 네트워크에서 다른 서비스와 겹치지 않는 테스트용 비밀번호를 사용하세요.

**한 PC에서 두 명을 테스트할 때**는 Unity의 **File → Build Profiles**에서 Windows를 선택하고 씬 목록에 `MainMenu`와 `Game`이 이 순서로 체크되어 있는지 확인합니다. **Build**로 저장소 밖에 빌드한 후 실행 파일 하나와 에디터 Play 화면 하나를 동시에 엽니다. 두 창 모두 `127.0.0.1:11021`을 입력하고 각자 다른 아이디(예시 `volleyDemoA`, `volleyDemoB`)로 가입합니다. 키보드 입력은 현재 선택한 창에만 적용되므로 두 사람이 동시에 조작하려면 PC 두 대를 사용하세요.

### 5. 매칭과 경기 진행

- **자동 매칭**은 두 사람이 광장에서 **자동 매칭**을 누르면 됩니다. 먼저 열린 공개방이 있다면 그 방에 우선 배정됩니다.
- **공개방**에서 만나려면 한 명이 **공개방 만들기**를 누르고 다른 한 명이 **방 목록**에서 방장 아이디를 확인한 뒤 **참가**를 누릅니다. 정원은 방장 포함 2명입니다. 이미 자동 매칭 대기자가 있으면 그 사람이 먼저 배정될 수 있습니다.
- 두 사람의 코트 로딩이 끝나면 2초 뒤 자동으로 서브합니다. 몸에 닿은 공은 자동으로 받아칩니다. 공이 상대 코트 바닥에 떨어지면 내가 1점을 얻고, 실점한 쪽이 다음 서브를 맡습니다.
- 먼저 3점을 얻으면 결과 창에 승패와 최종 점수가 표시됩니다. 온라인에서는 전적 저장 상태를 확인한 뒤 **광장으로**를 누릅니다. 연습 경기에서는 **다시 연습** 또는 **메인 메뉴로**를 선택합니다.

| 상황 | 조작 |
| --- | --- |
| 광장 이동 | WASD 또는 방향키 |
| 코트 이동 | W는 네트 쪽, S는 뒤쪽, A와 D는 카메라 기준 왼쪽과 오른쪽 |
| 점프 | 지면에서 Space |
| 스파이크 | 공이 가까울 때 Enter 또는 숫자패드 Enter |
| 채팅 | 왼쪽 아래 **광장 채팅** 또는 **경기 채팅**을 열고 Enter나 종이비행기 버튼으로 전송 |
| 나가기 | Esc. 채팅 입력 중에는 입력을 먼저 종료합니다. |
| 연습 재시작 | 연습 경기 결과 창에서 R |

### 6. 전적 확인과 종료

온라인 승패는 게임 서버가 자동으로 판정합니다. 일반 경기에서는 서버 콘솔에 `finish`를 입력할 필요가 없습니다. 광장에 돌아오면 누적 승패가 갱신됩니다. 연습 경기와 승패 확정 전에 취소된 경기는 전적에 반영되지 않습니다.

서버 담당자가 계정과 전적을 확인하려면 1단계의 **Redis 명령창**에서 다음을 실행합니다. 예시 이름을 실제 아이디로 바꾸세요. `EXISTS` 결과가 2라면 두 계정 키가 모두 있습니다.

```redis
EXISTS volleyDemoA volleyDemoB
HMGET volley:stats:volleyDemoA wins losses
HMGET volley:stats:volleyDemoB wins losses
```

[`HMGET`](https://redis.io/docs/latest/commands/hmget/)은 승리 횟수, 패배 횟수 순으로 반환합니다. 아직 기록이 없는 항목은 `(nil)`이며 게임에서는 0으로 표시합니다. 예를 들어 새 계정 A가 첫 경기를 이겼다면 A는 `1`과 `(nil)`, B는 `(nil)`과 `1`이 나옵니다.

테스트가 끝나면 클라이언트에서 **로그아웃**하고 **IOCP 서버 콘솔**에 `quit`을 입력합니다. Redis 명령창은 `exit`로 닫습니다.

### 실행이 안 될 때

| 증상 | 확인할 사항 |
| --- | --- |
| `Redis connection failed on port 6379` | 서버 PC에서 `PING` 응답과 Redis 포트를 확인하고 IOCP 서버를 다시 실행합니다. |
| 가입 응답 시간 초과 | 서버와 클라이언트가 모두 회원가입을 지원하는 버전인지 확인합니다. 가입 직후 응답만 유실됐다면 같은 아이디로 로그인을 시도합니다. |
| 로그인 실패 또는 중복 접속 | 가입한 서버 주소와 계정 정보를 확인합니다. 같은 계정은 동시에 두 번 접속할 수 없습니다. |
| 다른 PC에서 접속 실패 | 서버 PC의 IPv4 주소와 게임 포트를 확인합니다. 두 PC가 서로 통신 가능한 네트워크에 있고 서버 PC의 방화벽에서 해당 네트워크의 게임 서버 TCP `11021` 연결을 허용하는지 확인합니다. |
| 매칭 후 광장으로 돌아옴 | 두 클라이언트가 모두 15초 안에 준비 신호를 보내야 합니다. 두 쪽의 `Game` 씬 등록 상태와 접속 유지 여부를 확인합니다. |
| 서버 콘솔에서 한글이 깨짐 | 서버를 종료하고 PowerShell에서 `chcp 949`를 실행한 뒤 같은 창에서 2단계의 실행 파일을 직접 실행합니다. |

서버의 패킷 구조와 전적 저장 방식은 [서버 개발 문서](Server/README.md)에 정리되어 있습니다.

## 화면과 리소스 수정

두 씬의 Canvas는 uGUI 2.0.0과 TextMesh Pro를 사용합니다. [프리팹 폴더](Assets/Prefabs/UI)의 개별 프리팹을 열면 비활성 상태인 화면도 편집할 수 있습니다. 기준 해상도는 1280×720입니다.

| 화면 | 프리팹 |
| --- | --- |
| 메인·회원가입·로그인·조작법 | TitleMenu, SignUpDialog, LoginDialog, ControlsDialog |
| 광장·플레이어 | PlazaHud, PlazaPlayer |
| 공개방·한 줄 목록·대기실 | RoomDirectory, RoomListing, WaitingRoom |
| 경기 배정 | CourtLoading |
| 경기 점수판·결과 창 | GameCanvas, MatchHud, MatchResultDialog |
| 광장·경기 채팅 | ChatDock, ChatLine |

[아트 폴더](Assets/Artwork/UI)의 PNG는 각각 별도 스프라이트입니다. 버튼과 패널은 `Surfaces`의 이미지를 사용하며, 크기를 바꿀 때는 Image의 **Sliced** 설정을 유지합니다. 문구는 프리팹의 TextMesh Pro에서 바꿉니다. LINE Seed 한글 글꼴과 라이선스는 `Fonts` 폴더에 있습니다. Unity 밖에서 PNG만 교체할 때는 연결된 `.meta`를 유지합니다.

### 씬 구성

1. [MainMenu](Assets/Scene/MainMenu.unity)는 시작 씬입니다. [SkycourtCanvas](Assets/Prefabs/UI/SkycourtCanvas.prefab)에서 메인 메뉴, 회원가입, 로그인, 광장, 매칭, 채팅을 관리합니다.
2. 연습을 선택하거나 온라인 매칭이 성사되면 [Game](Assets/Scene/Game.unity)을 추가로 불러와 활성 씬으로 전환합니다. 기존 TCP 연결과 입력 시스템을 유지합니다. 코트 카메라와 조명, [GameCanvas](Assets/Prefabs/UI/GameCanvas.prefab)는 Game에 속합니다. 에디터에서 Game만 열고 실행하면 바로 연습 경기가 시작됩니다.
3. 종료 시 [MatchResultDialog](Assets/Prefabs/UI/MatchResultDialog.prefab)가 열립니다. 다시 연습하면 점수를 초기화하고, 복귀하면 Game 씬을 내립니다.

## 클라이언트 스크립트

| 폴더 | 담당 기능 |
| --- | --- |
| [GameLogic](Assets/Scripts/GameLogic) | Application/Match에서 경기 진행과 입력을, Domain/Match에서 연습용 경기 물리와 봇을 처리합니다. |
| [Network](Assets/Scripts/Network) | Core는 TCP 연결, Lobby는 [광장 접속과 매칭](Assets/Scripts/Network/Lobby/PlazaClient.cs), Lobby/Message는 공용 채팅 메시지, Match는 경기 패킷을 담당합니다. |
| [Objects](Assets/Scripts/Objects) | Lobby에서 광장 캐릭터와 이름표를, Match에서 3D 코트와 선수, 공을 표시합니다. |
| [Presentation/UI](Assets/Scripts/Presentation/UI) | [SkycourtUI](Assets/Scripts/Presentation/UI/SkycourtUI.cs)는 화면과 버튼을 연결합니다. Lobby는 [회원가입·로그인 창](Assets/Scripts/Presentation/UI/Lobby/AccountDialog.cs), 채팅창과 방 목록, Gameplay는 [경기 점수판](Assets/Scripts/Presentation/UI/Gameplay/MatchHud.cs)과 [결과 창](Assets/Scripts/Presentation/UI/Gameplay/MatchResultDialog.cs)을 담당합니다. |

## IOCP 서버의 3D 경기 연동

기존 5바이트 TCP 헤더와 로그인·매칭·결과 저장 흐름을 사용합니다. [VolleyballGame.cpp](Server/IOCPServer_FinalProject/VolleyballGame.cpp)에서 방마다 경기를 계산하고 [PacketManager.cpp](Server/IOCPServer_FinalProject/PacketManager.cpp)에서 입력과 전적 저장을 처리합니다.

1. 기존 광장 매칭 후 두 참가자에게 `247`(자리 배정) → `232`(경기 ID) → `262`(준비 상태 및 초기 좌표)를 보냅니다. Unity는 첫 준비 상태를 받으면 3D 화면을 열고 `260`을 보냅니다. 두 사람의 `260`이 도착하면 카운트다운을 시작합니다.
2. `261`을 받으면 접속 세션을 기준으로 경기와 선수 자리를 확인합니다. 좌우·앞뒤 축은 최신 값을 저장하고 점프·스파이크는 한 번만 소비합니다. 새 입력 없이 일정 시간이 지나면 양축을 0으로 만듭니다. 유효한 입력은 경기 틱에서 적용합니다.
3. 서버는 60Hz 고정 스텝으로 이동, 점프, 공 중력과 충돌, 득점을 계산합니다. `262`에는 좌표와 점수를 함께 넣어 두 참가자에게 초당 20회 전송합니다. 서브, 타격, 득점, 종료가 발생한 틱에도 즉시 전송합니다.
4. 3점에 도달하면 승자를 확정하고 기존 결과 저장 경로에 넘깁니다. `262`(종료 상태와 최종 점수)로 결과 창을 열고 `233`(저장 결과)으로 전적 반영 상태를 표시합니다. `241`(광장 복귀)이 와도 결과 창을 닫기 전까지 광장 이동은 잠깁니다. `215`(나가기 요청)로 경기가 취소되면 `248`(경기 취소)과 `241`을 받아 광장으로 돌아갑니다.

### 좌표와 경기 상태

- 월드 원점은 코트 가운데 바닥입니다. `X`는 두 진영을 잇고, `Y`는 바닥에서의 높이, `Z`는 코트 폭입니다. 왼쪽 자리 0은 `X < 0`, 오른쪽 자리 1은 `X > 0`입니다.
- 코트 바닥은 `Y = 0`, 범위는 `X = ±8`, `Z = ±4.5`입니다. 네트는 `X = 0`에 있고, 높이는 `1.65`, 반두께는 `0.075`입니다. 공 반지름은 `0.26`, 선수 반지름은 `0.43`입니다. 선수 좌표는 발 위치, 공 좌표는 중심입니다.
- 카메라 기준 앞쪽 벡터는 자리 0에서 `(+1, 0, 0)`, 자리 1에서 `(-1, 0, 0)`입니다. 오른쪽 벡터는 `(0, 1, 0) × 앞쪽`입니다. 스파이크는 각 선수의 앞쪽으로 칩니다.
- 연습 모드의 일반 타격과 스파이크는 타격마다 네트 방향을 기준으로 수평 각도 `-15°~+15°`를 한 번 뽑습니다. 일반 타격은 수평 속력 `8.8`, 위쪽 속도 `6.4`로, 스파이크는 수평 속력 `14.4`, 위쪽 속도 `4.7`로 시작합니다. 온라인에서는 서버가 이 각도와 속도를 정해 상태를 전송합니다.
- 경기 단계는 `0 준비`, `1 카운트다운`, `2 랠리`, `3 득점 후 대기`, `4 종료`입니다. 서브마다 랠리 번호를 올려 초기 위치를 즉시 반영합니다. `HitNumber`는 경기 내 공 타격마다 올리고, `Hit`는 `0 없음`, `1 일반 반사`, `2 스파이크`입니다.

### 경기 패킷 본문

공통 본문은 `Version UInt8(1)` 다음에 널 종료한 GUID 문자열 `MatchId[37]`입니다. 숫자는 리틀 엔디언, 좌표와 속도는 IEEE 754 Float32입니다. 오프셋과 크기는 5바이트 헤더 뒤의 본문을 기준으로 합니다.

| ID | 방향 | 본문 |
| --- | --- | --- |
| 260 | Unity → 서버 | 공통 38바이트 |
| 261 | Unity → 서버 | 공통 + `Sequence UInt32 @38`, `Horizontal Int8 @42`, `Forward Int8 @43`, `Actions UInt8 @44`. 총 45바이트 |
| 262 | 서버 → Unity | 공통 + 아래 경기 상태. 총 102바이트 |

입력 방향값은 각각 `-1, 0, 1`입니다. `Actions`의 비트 0은 점프, 비트 1은 스파이크입니다. Unity는 카운트다운과 랠리에서 약 30Hz로 입력을 보내며, 방향 전환과 일회성 버튼 입력은 즉시 보냅니다.

| 262 오프셋 | 필드 | 형식 |
| --- | --- | --- |
| 38 | 서버 틱 번호 | UInt32 |
| 42 | 경기 단계 | UInt8 |
| 43 | 현 단계 남은 시간(ms) | UInt16 |
| 45, 46, 47 | 왼쪽 점수, 오른쪽 점수, 서브 자리 | 각 UInt8 |
| 48, 50 | 랠리 번호, 경기 내 타격 번호 | 각 UInt16 |
| 52, 53 | 타격 종류, 타격한 자리 | 각 UInt8 |
| 54, 66, 78, 90 | 왼쪽 선수 위치, 오른쪽 선수 위치, 공 위치, 공 속도 | 각 Float32 × 3, `X Y Z` 순서 |

Unity의 직렬화는 [VolleyballProtocol.cs](Assets/Scripts/Network/Match/VolleyballProtocol.cs), 경기 물리와 봇의 기준 구현은 [VolleyballPractice.cs](Assets/Scripts/GameLogic/Domain/Match/VolleyballPractice.cs)에 있습니다.

### 경기방 채팅

Unity는 현재 IOCP 경기방의 채팅 패킷을 사용합니다. 문자열은 UTF-8이고 배열 안에서 널 종료합니다. 같은 방의 두 참가자가 받는 `223` 통지를 그대로 표시합니다.

| ID | 방향 | 본문 |
| --- | --- | --- |
| 221 | Unity → 서버 | `Message[257]`. 최대 256바이트 + 널 종료 |
| 222 | 서버 → 요청자 | `Result Int16`. 성공은 0 |
| 223 | 서버 → 방 참가자 | `UserID[33]` 다음에 `Message[257]`. 총 290바이트 |
