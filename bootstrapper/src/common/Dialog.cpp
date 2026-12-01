#include "Dialog.h"
#include "Channel.h"
#include "resource.h"
#include <commctrl.h>
#include <windowsx.h>

#pragma comment(lib, "comctl32.lib")

namespace rbx {

namespace {
constexpr UINT WM_SETMSG = WM_APP + 1, WM_PROGRESS = WM_APP + 2, WM_MARQUEE = WM_APP + 3, WM_ERROR = WM_APP + 4,
	WM_SUCCESS = WM_APP + 5, WM_CLOSEDLG = WM_APP + 6;
constexpr int ID_CANCEL = 1, ID_OK = 2, ID_LAUNCH = 3;
enum { B_OK, B_OK_ON, B_CANCEL, B_CANCEL_ON, B_LAUNCH, B_LAUNCH_ON, B_LOGO, B_SUCCESS };
}

Dialog::Dialog(HINSTANCE inst, bool hasLaunchButton) : inst_(inst), hasLaunch_(hasLaunchButton)
{
	answered_ = CreateEventW(nullptr, FALSE, FALSE, nullptr);
	white_ = CreateSolidBrush(RGB(255, 255, 255));
	icon_ = LoadIconW(inst_, MAKEINTRESOURCEW(IDI_APP));
	INITCOMMONCONTROLSEX c{ sizeof(c), ICC_PROGRESS_CLASS };
	InitCommonControlsEx(&c);
	Create();
}

Dialog::~Dialog()
{
	for (auto b : bmps_) if (b) DeleteObject(b);
	if (font_) DeleteObject(font_);
	DeleteObject(white_);
	CloseHandle(answered_);
}

HBITMAP Dialog::Bmp(int id1x, int id2x)
{
	// @2x art on high dpi screens, like the 2016 assets folder
	HBITMAP b = scale_ >= 1.5f ? (HBITMAP)LoadImageW(inst_, MAKEINTRESOURCEW(id2x), IMAGE_BITMAP, 0, 0, LR_CREATEDIBSECTION) : nullptr;
	if (!b) b = (HBITMAP)LoadImageW(inst_, MAKEINTRESOURCEW(id1x), IMAGE_BITMAP, 0, 0, LR_CREATEDIBSECTION);
	return b;
}

void Dialog::Create()
{
	WNDCLASSEXW wc{ sizeof(wc) };
	wc.lpfnWndProc = Proc;
	wc.hInstance = inst_;
	wc.lpszClassName = L"RophixBootstrapperDialog";
	wc.hbrBackground = white_;
	wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
	wc.hIcon = icon_;
	RegisterClassExW(&wc);

	HDC screen = GetDC(nullptr);
	scale_ = GetDeviceCaps(screen, LOGPIXELSX) / 96.0f;
	ReleaseDC(nullptr, screen);
	int w = int(500 * scale_), h = int(320 * scale_);
	RECT work;
	SystemParametersInfoW(SPI_GETWORKAREA, 0, &work, 0);
	hwnd_ = CreateWindowExW(WS_EX_APPWINDOW, wc.lpszClassName, (hasLaunch_ ? channel::Title(L"Rophix Studio") : channel::Title(L"Rophix")).c_str(), WS_POPUP | WS_CLIPCHILDREN,
		work.left + (work.right - work.left - w) / 2, work.top + (work.bottom - work.top - h) / 2, w, h, nullptr, nullptr, inst_, this);

	bmps_[B_OK] = Bmp(IDB_BTN_OK, IDB_BTN_OK_2X);
	bmps_[B_OK_ON] = Bmp(IDB_BTN_OK_ON, IDB_BTN_OK_ON_2X);
	bmps_[B_CANCEL] = Bmp(IDB_BTN_CANCEL, IDB_BTN_CANCEL_2X);
	bmps_[B_CANCEL_ON] = Bmp(IDB_BTN_CANCEL_ON, IDB_BTN_CANCEL_ON_2X);
	bmps_[B_LOGO] = Bmp(IDB_LOGO, IDB_LOGO_2X);
	bmps_[B_SUCCESS] = Bmp(IDB_SUCCESS_TEXT, IDB_SUCCESS_TEXT_2X);
	if (hasLaunch_)
	{
		bmps_[B_LAUNCH] = Bmp(IDB_BTN_LAUNCH, IDB_BTN_LAUNCH_2X);
		bmps_[B_LAUNCH_ON] = Bmp(IDB_BTN_LAUNCH_ON, IDB_BTN_LAUNCH_ON_2X);
	}

	auto pic = [&](HBITMAP b, int id, bool visible) {
		HWND c = CreateWindowExW(0, WC_STATIC, L"", WS_CHILD | SS_BITMAP | SS_NOTIFY | (visible ? WS_VISIBLE : 0), 0, 0, 0, 0, hwnd_,
			(HMENU)(INT_PTR)id, inst_, nullptr);
		SendMessageW(c, STM_SETIMAGE, IMAGE_BITMAP, (LPARAM)b);
		return c;
	};
	logo_ = pic(bmps_[B_LOGO], 0, true);
	success_ = pic(bmps_[B_SUCCESS], 0, false);
	cancel_ = pic(bmps_[B_CANCEL], ID_CANCEL, true);
	ok_ = pic(bmps_[B_OK], ID_OK, false);
	if (hasLaunch_) launch_ = pic(bmps_[B_LAUNCH], ID_LAUNCH, false);
	for (HWND b : { cancel_, ok_, launch_ }) if (b) SetWindowSubclass(b, ButtonProc, 1, (DWORD_PTR)this);

	font_ = CreateFontW(-int(11 * scale_ * 96 / 72), 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Tahoma");
	text_ = CreateWindowExW(0, WC_STATIC, L"", WS_CHILD | WS_VISIBLE | SS_CENTER | SS_ENDELLIPSIS, 0, 0, 0, 0, hwnd_, nullptr, inst_, nullptr);
	SendMessageW(text_, WM_SETFONT, (WPARAM)font_, TRUE);
	bar_ = CreateWindowExW(0, PROGRESS_CLASSW, nullptr, WS_CHILD | WS_VISIBLE | PBS_SMOOTH, 0, 0, 0, 0, hwnd_, nullptr, inst_, nullptr);
	SendMessageW(bar_, PBM_SETRANGE32, 0, 1000);
	Layout();
}

void Dialog::Layout()
{
	auto s = [&](int v) { return int(v * scale_); };
	int w = s(500), h = s(320);
	SetWindowPos(logo_, nullptr, w / 2 - s(45), s(70), s(90), s(90), SWP_NOZORDER);
	SetWindowPos(text_, nullptr, s(5), s(200), w - s(10), s(22), SWP_NOZORDER);
	SetWindowPos(bar_, nullptr, s(24), s(242), s(452), s(20), SWP_NOZORDER);
	SetWindowPos(success_, nullptr, w / 2 - s(225), s(200), s(450), s(48), SWP_NOZORDER);
	SetWindowPos(cancel_, nullptr, w / 2 - s(65), h - s(55), s(130), s(44), SWP_NOZORDER);
	if (launch_)
	{
		// studio: Launch Studio and OK side by side
		SetWindowPos(launch_, nullptr, w / 2 - s(140), h - s(55), s(130), s(44), SWP_NOZORDER);
		SetWindowPos(ok_, nullptr, w / 2 + s(10), h - s(55), s(130), s(44), SWP_NOZORDER);
	}
	else SetWindowPos(ok_, nullptr, w / 2 - s(65), h - s(55), s(130), s(44), SWP_NOZORDER);
}

void Dialog::Show()
{
	ShowWindow(hwnd_, SW_SHOWNORMAL);
	SetForegroundWindow(hwnd_);
}

void Dialog::SetMessage(std::string_view text) { PostMessageW(hwnd_, WM_SETMSG, 0, (LPARAM) new std::wstring(Widen(text))); }
void Dialog::SetMarquee(bool on) { PostMessageW(hwnd_, WM_MARQUEE, on, 0); }

void Dialog::SetProgress(uint64_t done, uint64_t total)
{
	if (!total) { SetMarquee(true); return; }
	static std::atomic<int> last{ -1 };
	int permille = int(std::min<uint64_t>(1000, done * 1000 / total));
	if (permille == last.exchange(permille)) return; // don't flood the queue
	PostMessageW(hwnd_, WM_PROGRESS, permille, 0);
}

void Dialog::Error(std::string_view text, bool info)
{
	PostMessageW(hwnd_, WM_ERROR, info, (LPARAM) new std::wstring(Widen(text)));
	WaitForSingleObject(answered_, INFINITE);
}

Dialog::Finish Dialog::Success()
{
	BOOL posted = PostMessageW(hwnd_, WM_SUCCESS, 0, 0);
	DWORD w = WaitForSingleObject(answered_, INFINITE);
	Log("success prompt: posted {} wait {} answer {}", posted, w, answer_.load());
	return answer_ == ID_LAUNCH ? Finish::Launch : Finish::Ok;
}

void Dialog::Close() { closing_ = true; PostMessageW(hwnd_, WM_CLOSEDLG, 0, 0); }

int Dialog::Run()
{
	MSG m;
	while (GetMessageW(&m, nullptr, 0, 0) > 0)
	{
		TranslateMessage(&m);
		DispatchMessageW(&m);
	}
	return 0;
}

LRESULT CALLBACK Dialog::Proc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
	if (msg == WM_NCCREATE) SetWindowLongPtrW(hwnd, GWLP_USERDATA, (LONG_PTR)((CREATESTRUCTW*)lp)->lpCreateParams);
	auto self = (Dialog*)GetWindowLongPtrW(hwnd, GWLP_USERDATA);
	if (self && self->hwnd_ == hwnd) return self->Handle(msg, wp, lp);
	return DefWindowProcW(hwnd, msg, wp, lp);
}

// bitmap buttons: hover swaps to the -ON art (2016 CancelButtonProc), click = WM_COMMAND to the dialog
LRESULT CALLBACK Dialog::ButtonProc(HWND b, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR ref)
{
	auto self = (Dialog*)ref;
	int id = GetDlgCtrlID(b);
	int off = id == ID_CANCEL ? B_CANCEL : id == ID_OK ? B_OK : B_LAUNCH;
	switch (msg)
	{
	case WM_SETCURSOR:
		SetCursor(LoadCursorW(nullptr, IDC_HAND));
		return TRUE;
	case WM_MOUSEMOVE:
	{
		TRACKMOUSEEVENT t{ sizeof(t), TME_LEAVE, b, 0 };
		TrackMouseEvent(&t);
		SendMessageW(b, STM_SETIMAGE, IMAGE_BITMAP, (LPARAM)self->bmps_[off + 1]);
		break;
	}
	case WM_MOUSELEAVE:
		SendMessageW(b, STM_SETIMAGE, IMAGE_BITMAP, (LPARAM)self->bmps_[off]);
		break;
	case WM_NCDESTROY:
		RemoveWindowSubclass(b, ButtonProc, 1);
		break;
	}
	return DefSubclassProc(b, msg, wp, lp);
}

LRESULT Dialog::Handle(UINT msg, WPARAM wp, LPARAM lp)
{
	switch (msg)
	{
	case WM_NCHITTEST:
	{
		LRESULT r = DefWindowProcW(hwnd_, msg, wp, lp);
		return r == HTCLIENT ? HTCAPTION : r; // drag anywhere
	}
	case WM_CTLCOLORSTATIC:
		SetTextColor((HDC)wp, RGB(25, 25, 25));
		SetBkMode((HDC)wp, TRANSPARENT);
		return (LRESULT)white_;
	case WM_PAINT:
	{
		PAINTSTRUCT ps;
		HDC dc = BeginPaint(hwnd_, &ps);
		RECT r;
		GetClientRect(hwnd_, &r);
		FillRect(dc, &r, white_);
		HPEN pen = CreatePen(PS_SOLID, 1, RGB(184, 184, 184)); // 2016 grey border
		auto old = SelectObject(dc, pen);
		SelectObject(dc, GetStockObject(NULL_BRUSH));
		Rectangle(dc, 0, 0, r.right, r.bottom);
		SelectObject(dc, old);
		DeleteObject(pen);
		EndPaint(hwnd_, &ps);
		return 0;
	}
	case WM_COMMAND:
		if (HIWORD(wp) == STN_CLICKED)
		{
			int id = LOWORD(wp);
			if (id == ID_CANCEL && !successShown_) { g_cancel = true; SetMessage("Cancelling..."); }
			if ((id == ID_OK || id == ID_LAUNCH) && successShown_) { answer_ = id; SetEvent(answered_); }
		}
		return 0;
	case WM_CLOSE:
		if (successShown_) { answer_ = ID_OK; SetEvent(answered_); }
		else g_cancel = true; // taskbar close = cancel, the worker ends the loop
		return 0;
	case WM_SETMSG:
	{
		std::unique_ptr<std::wstring> s((std::wstring*)lp);
		SetWindowTextW(text_, s->c_str());
		return 0;
	}
	case WM_MARQUEE:
		if (!!wp != marquee_)
		{
			marquee_ = !!wp;
			LONG_PTR st = GetWindowLongPtrW(bar_, GWL_STYLE);
			SetWindowLongPtrW(bar_, GWL_STYLE, marquee_ ? st | PBS_MARQUEE : st & ~PBS_MARQUEE);
			SendMessageW(bar_, PBM_SETMARQUEE, marquee_, 30);
		}
		return 0;
	case WM_PROGRESS:
		if (marquee_) Handle(WM_MARQUEE, 0, 0);
		SendMessageW(bar_, PBM_SETPOS, wp, 0);
		return 0;
	case WM_ERROR:
	{
		std::unique_ptr<std::wstring> s((std::wstring*)lp);
		ShowWindow(hwnd_, SW_SHOWNORMAL);
		MessageBoxW(hwnd_, s->c_str(), L"Rophix", MB_OK | (wp ? MB_ICONINFORMATION : MB_ICONERROR));
		SetEvent(answered_);
		return 0;
	}
	case WM_SUCCESS:
		successShown_ = true;
		ShowWindow(text_, SW_HIDE);
		ShowWindow(bar_, SW_HIDE);
		ShowWindow(cancel_, SW_HIDE);
		ShowWindow(success_, SW_SHOW);
		ShowWindow(ok_, SW_SHOW);
		if (launch_) ShowWindow(launch_, SW_SHOW);
		ShowWindow(hwnd_, SW_SHOWNORMAL);
		SetForegroundWindow(hwnd_);
		return 0;
	case WM_CLOSEDLG:
		DestroyWindow(hwnd_);
		return 0;
	case WM_DESTROY:
		PostQuitMessage(0);
		return 0;
	}
	return DefWindowProcW(hwnd_, msg, wp, lp);
}

} // namespace rbx
