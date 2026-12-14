#pragma once
#include <windows.h>

// The renderer owns the camera and layout cache. Strings passed by a client are
// copied into shared DirectWrite layouts before the call returns.
struct TextHit {
    int row;
    int column;
};

struct MapHit {
    int card;
    int step;
    int approval;
};

extern "C" {
__declspec(dllexport) BOOL cf_map_attach(HWND window);
__declspec(dllexport) void cf_map_begin(HWND window);
__declspec(dllexport) BOOL cf_map_add_card(HWND window, int id, float x, float y,
    LPCWSTR title, LPCWSTR path, LPCWSTR steps, int approved, int selected, int active);
// Negative index adds a summary. Non-negative indices identify linked findings.
__declspec(dllexport) void cf_map_annotate(HWND window, int id, int index, LPCWSTR text);
__declspec(dllexport) BOOL cf_map_add_evidence(HWND window, int id, LPCWSTR path, LPCWSTR preview, int approved);
__declspec(dllexport) BOOL cf_map_add_folder(HWND window, int id, LPCWSTR name, int heading);
__declspec(dllexport) void cf_map_set_file_status(HWND window, int id, int status);
__declspec(dllexport) void cf_map_reset_camera(HWND window, float zoom);
__declspec(dllexport) void cf_map_select_evidence(HWND window, int id, int checked);
__declspec(dllexport) void cf_map_evidence_header(HWND window, float x, float y, int count, int lines, int covered);
// After all routes are known, move columns once and return the evidence header offset.
__declspec(dllexport) float cf_map_space_columns(HWND window);
__declspec(dllexport) float cf_map_height(HWND window, int id);
__declspec(dllexport) void cf_map_place(HWND window, int id, float x, float y);
__declspec(dllexport) void cf_map_approve(HWND window, int id, int value);
__declspec(dllexport) void cf_map_connect(HWND window, int from, int to);
__declspec(dllexport) void cf_map_route(HWND window, int from, int to, int kind, int anchor, LPCWSTR caption);
__declspec(dllexport) void cf_map_connection_detail(HWND window, int full);
__declspec(dllexport) void cf_map_commit(HWND window);
__declspec(dllexport) void cf_map_pan(HWND window, float dx, float dy);
__declspec(dllexport) void cf_map_zoom(HWND window, float x, float y, float amount);
__declspec(dllexport) void cf_map_fit(HWND window);
__declspec(dllexport) int cf_map_zoom_percent(HWND window);
__declspec(dllexport) void cf_map_center(HWND window, int card);
__declspec(dllexport) void cf_map_focus(HWND window, int card, int step);
__declspec(dllexport) void cf_map_theme(HWND window, BOOL dark);
__declspec(dllexport) MapHit cf_map_hit(HWND window, float x, float y);
__declspec(dllexport) void cf_diff_word(HWND window, LPCWSTR word);
__declspec(dllexport) void cf_diff_begin(HWND window);
__declspec(dllexport) void cf_diff_row(HWND window, LPCWSTR number, LPCWSTR sign, LPCWSTR text, int kind);
__declspec(dllexport) void cf_diff_token(HWND window, int row, int first, int last, int kind);
__declspec(dllexport) void cf_diff_set_font_size(HWND window, int pixels);
__declspec(dllexport) void cf_diff_focus(HWND window, int row);
__declspec(dllexport) void cf_diff_match(HWND window, int row, int first, int last);
__declspec(dllexport) void cf_diff_scroll(HWND window, float dx, float dy);
// 0 outside the tracks, 1 vertical, 2 horizontal.
__declspec(dllexport) int cf_diff_scrollbar_at(HWND window, float x, float y);
__declspec(dllexport) void cf_diff_drag_scrollbar(HWND window, int axis, float coordinate, BOOL begin);
__declspec(dllexport) TextHit cf_diff_hit(HWND window, float x, float y);
__declspec(dllexport) void cf_diff_select(HWND window, int first_row, int first_column, int last_row, int last_column);
__declspec(dllexport) BOOL cf_map_capture(HWND window, LPCWSTR path);
__declspec(dllexport) HRESULT cf_map_device(HWND window);
}
