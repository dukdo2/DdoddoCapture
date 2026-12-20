# 또또캡처 (DdoddoCapture)

PrtSc 키 하나로 영역·자유형·창·전체 캡처를 하는 가벼운 윈도우 캡처 프로그램.

## 설치
- 압축을 풀고 `DdoddoCapture.exe` 를 실행한다. 설치 과정은 없다.
- Windows 10/11 (64비트)과 [.NET 10 데스크톱 런타임](https://dotnet.microsoft.com/download/dotnet/10.0)이 필요하다.
- 지울 때: 설정에서 "윈도우 시작 시 실행"을 끄고, 트레이에서 종료한 뒤 exe 를 지운다.

## 쓰는 법
- 실행하면 트레이에 아이콘만 뜬다.
- **PrtSc** → 가장 최근에 쓴 방식(자유, 창, 전체 화면)으로 바로 캡처한다. 처음에는 자유 캡처.
  - **자유 캡처** (Shift+PrtSc): 화면이 멈추면 드래그한 영역. `Tab` 을 누르면 자유형(올가미), 바깥은 투명
  - **창 캡처** (Alt+PrtSc): 창 위에 마우스를 올리고 클릭 (바탕 화면이면 모니터)
  - **전체 화면 캡처** (Ctrl+PrtSc): 누르는 즉시 모든 모니터
- 캡처 화면에서 `1` 자유, `2` 창, `3` 전체로 바꿀 수 있다. `M` 은 마우스가 있는 모니터, 방향키는 커서 1픽셀 이동, `Esc` / 오른쪽 클릭은 취소
- 트레이 메뉴에서도 방식을 고를 수 있고, 체크 표시가 다음 PrtSc 의 방식이다
- 캡처하면 클립보드 복사 + `사진\또또캡처\캡처_날짜_시각.png` 저장 + 오른쪽 아래 미리보기
  (미리보기 클릭: 파일 열기, 오른쪽 클릭: 폴더에서 보기)
- 트레이 오른쪽 클릭 → 설정: 저장 폴더, 파일 이름, 자동 저장, 클립보드, 미리보기, 커서 포함, 돋보기, 윈도우 시작 시 실행

## 빌드
- .NET 10 SDK 필요. 빌드 출력은 `%LOCALAPPDATA%\DdoddoCapture.build\` (프로젝트 폴더 밖).
- 개발 빌드: `dotnet build src\DdoddoCapture\DdoddoCapture.csproj`
- 배포본(단일 exe, .NET 10 데스크톱 런타임 필요): `tools\publish.ps1` → `dist\DdoddoCapture.exe`
- 아이콘 다시 만들기: `tools\make-icon.ps1`
- 시험: `DdoddoCapture.exe --selftest <png경로>` 는 화면 전체를 한 장 찍고 끝난다.

## 파일
- 설정 `%APPDATA%\DdoddoCapture\settings.json`, 로그 `%APPDATA%\DdoddoCapture\log.txt`

## 라이선스
MIT. `LICENSE.txt` 참고.

## v0.4.0
- 캡처 화면에 화살표, 사각형 테두리, 모자이크 주석을 추가하고 Ctrl+Z로 취소할 수 있습니다.
- 주석이 포함된 이미지를 복사하거나 PNG로 저장할 수 있습니다.
- 설정에서 캡처 후 편집 창을 바로 열 수 있으며, 토스트를 눌러 편집할 수도 있습니다.
- `tools\publish.ps1 -Installer`로 Inno Setup 설치 파일을 만들 수 있습니다.
