namespace DdoddoCapture;

/// <summary>현재 또는 최신 릴리스의 변경 사항을 표시한다.</summary>
internal sealed class NotesForm : Form
{
    private readonly string _pageUrl;

    internal NotesForm(ReleaseInfo? release = null, string themeMode = "system")
    {
        var version = release?.Version ?? UpdateChecker.CurrentVersion;
        _pageUrl = release?.PageUrl ?? "https://github.com/dukdo2/DdoddoCapture/releases";
        Text = $"또또캡처 {version} 바뀐 점";
        ClientSize = new Size(600, 470);
        MinimumSize = new Size(480, 360);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = new Font("맑은 고딕", 10f);
        BackColor = Color.White;

        var header = new Label
        {
            Text = $"버전 {version}의 바뀐 점",
            Dock = DockStyle.Top,
            Height = 58,
            Padding = new Padding(20, 15, 20, 8),
            Font = new Font("맑은 고딕", 13F, FontStyle.Bold),
        };
        var notes = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(249, 250, 249),
            DetectUrls = false,
            WordWrap = true,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            Text = string.IsNullOrWhiteSpace(release?.Notes)
                ? $"또또캡처 {UpdateChecker.CurrentVersion}\n\nv1.4.0 변경 사항\n• 투명 위젯과 작업 표시줄 위 창을 화면에 보이는 순서대로 선택하고, Tab 또는 마우스 휠로 겹친 창을 바꿉니다\n• 화면 녹화 메뉴에서 영역을 지정해 MP4 또는 GIF로 저장합니다. 일시정지, 재개, 중지, 취소를 지원합니다\n• MP4는 Windows 내장 Media Foundation으로 만들며 별도 녹화 프로그램을 설치하지 않습니다\n\nv1.3.0 변경 사항\n• 캡처한 화면의 글자를 복사합니다. 편집 창과 보관함의 [텍스트 복사]를 누르세요 (Ctrl+Shift+C)\n• 편집 창의 텍스트 선택(8)으로 원하는 글자만 끌어서 복사합니다\n• 글자 인식은 Windows 에 들어 있는 기능으로 이 PC 안에서 처리하며, 이미지를 밖으로 보내지 않습니다\n\nv1.2.1 변경 사항\n• 보관함 썸네일을 필요할 때만 만들어 메모리를 덜 씁니다\n• 트레이에서 쉬는 동안 메모리를 정리합니다\n\nv1.2.0 변경 사항\n• 캡처 화면에서 5 키를 누르면 보관함이 바로 열립니다 (옵션에서 키를 바꿀 수 있습니다)\n\nv1.1.0 변경 사항\n• 창 캡처에서 작업 표시줄, 위젯, 도구 창, 화면에 고정한 창까지 눈에 보이는 모든 창을 고를 수 있습니다\n• 편집 창에서 선 굵기를 1-24px 로 자유롭게 정할 수 있습니다 (숫자 입력, [ ] 키로 1px 씩 조절, 마지막 굵기 기억)\n\nv1.0.1 변경 사항\n• 캡처를 100장까지 쌓아 두어도 메모리를 훨씬 적게 씁니다 (오래된 캡처는 임시 파일로 보관)\n• 캡처할 때 이미지를 한 번만 압축해 저장과 복사가 더 빨라졌습니다\n• 큰 이미지를 편집할 때 확대, 이동이 더 부드럽습니다\n• PrtSc 를 누른 뒤 캡처 화면이 더 빠르게 뜹니다\n• 키보드 입력 처리를 가볍게 해 다른 프로그램 사용에 주는 영향을 줄였습니다\n\nv1.0.0 변경 사항\n• 편집 창에 형광펜, 번호 배지, 글자, 자르기 도구를 더했습니다\n• 선 굵기를 얇게, 보통, 굵게 세 단계로 고를 수 있습니다\n• 모자이크가 훨씬 빨라져 큰 화면도 바로 처리됩니다\n• 되돌리기는 100단계까지 되고, 자르기도 되돌리거나 초기화로 원본에서 다시 시작할 수 있습니다\n• 캡처를 항상 위 창으로 화면에 고정해 두고 참고할 수 있습니다 (끌어서 이동, 휠로 크기, Ctrl+휠로 투명도)\n• 보관함에서 이미지를 탐색기나 메신저로 바로 끌어다 놓을 수 있습니다\n• 보관함에서 Enter 나 더블클릭으로 바로 편집하고, P 로 화면에 고정합니다\n• 이미지 해상도와 대략의 용량을 보관함에서 볼 수 있습니다\n• 영역을 끌 때 보이는 크기 표시를 더 또렷하게 바꿨습니다\n\nv0.5.0 변경 사항\n• 캡처 방식 선택 단축키를 1, 2, 3, 4 네 개로 줄였습니다 (자유 영역, 창 선택, 전체 화면, 현재 모니터)\n• Tab 으로 사각형과 자유형을 바꾸고, 지금 쓰는 모양이 켜진 칸으로 보입니다\n• 호출 키와 캡처 화면 키 7개를 옵션에서 직접 바꿀 수 있습니다\n• 캡처하면 클립보드에 복사되고, 최근 캡처가 보관함에 쌓입니다 (1-100장, 기본 20장)\n• 미리보기 알림을 누르면 보관함이 열려 다시 복사, 저장, 편집할 수 있습니다\n• 보관함과 옵션 창 아래에 버전, 후원, 바뀐 점, 정보를 바로 열 수 있게 모았습니다\n\nv0.4.1 변경 사항\n• PrtSc 단독 입력 시 캡처 방식을 고르는 팝업 표시\n• 숫자 키캡 팝업에서 자유 영역, 창, 전체 화면, 모니터 캡처 선택\n• 팝업 버튼을 눌러도 드래그 선택이 시작되지 않도록 개선\n\nv0.4.0 변경 사항\n• 화살표, 사각형, 모자이크 주석 편집\n• 편집 결과 복사와 PNG 저장\n• 캡처 후 바로 편집 창 열기 설정\n• 설치 파일 패키징 지원\n\n화면 테마와 캡처 지연을 설정할 수 있습니다."
                : release.Notes.Trim(),
            Margin = new Padding(20, 0, 20, 0),
        };
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(12, 10, 16, 8),
        };
        var close = new Button { Text = "닫기", Width = 86, Height = 30, DialogResult = DialogResult.Cancel };
        var download = new Button { Text = "다운로드 페이지 열기", AutoSize = true, Height = 30 };
        download.Click += (_, _) => UpdateChecker.OpenUrl(_pageUrl);
        footer.Controls.Add(close);
        footer.Controls.Add(download);
        Controls.Add(notes);
        Controls.Add(footer);
        Controls.Add(header);
        CancelButton = close;
        ThemeHelper.Apply(this, themeMode);
    }
}
