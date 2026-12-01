#pragma once
#include "Util.h"

namespace rbx {

// the 2016 bootstrapper window: white 500x320 borderless box, logo, one line of status, progress bar,
// bitmap Cancel button; after a site install the success text + OK (player) or Launch Studio (studio).
// Created and pumped on the main thread; every setter is safe to call from the worker thread.
class Dialog
{
public:
	enum class Finish { Ok, Launch };

	Dialog(HINSTANCE inst, bool hasLaunchButton);
	~Dialog();

	void Show();
	void SetMessage(std::string_view text);
	void SetProgress(uint64_t done, uint64_t total); // 0 total = marquee
	void SetMarquee(bool on);
	void Error(std::string_view text, bool info = false); // message box, blocks the worker until dismissed
	Finish Success();                                // blocks the worker until OK / Launch / close
	void Close();                                    // ends the message loop

	int Run();                                       // main thread message loop
	HWND Hwnd() const { return hwnd_; }

private:
	static LRESULT CALLBACK Proc(HWND, UINT, WPARAM, LPARAM);
	static LRESULT CALLBACK ButtonProc(HWND, UINT, WPARAM, LPARAM, UINT_PTR, DWORD_PTR);
	LRESULT Handle(UINT, WPARAM, LPARAM);
	void Create();
	void Layout();
	HBITMAP Bmp(int id1x, int id2x);

	HINSTANCE inst_;
	bool hasLaunch_;
	float scale_ = 1.0f;
	HWND hwnd_ = nullptr, logo_ = nullptr, text_ = nullptr, bar_ = nullptr, cancel_ = nullptr, ok_ = nullptr, launch_ = nullptr, success_ = nullptr;
	HFONT font_ = nullptr;
	HBRUSH white_ = nullptr;
	HICON icon_ = nullptr;
	HBITMAP bmps_[8]{};
	bool marquee_ = false, successShown_ = false;
	HANDLE answered_ = nullptr;
	std::atomic<int> answer_{ 0 };
	std::atomic<bool> closing_{ false };
};

} // namespace rbx
