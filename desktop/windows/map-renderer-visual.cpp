#include "map-renderer.h"
#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cwchar>
#include <string>
#include <vector>

namespace {
constexpr int card_x = 24;
constexpr int card_y = 22;
constexpr int width = 440;
constexpr int height = 302;

void selected_card(HWND window) {
    cf_map_add_card(window, 0, card_x, card_y, L"Split the discount", L"italianInvoiceDiscount.ts",
        L"Add up the VAT group amounts.\n"
        L"Return no positions if the total has the wrong sign or is zero.\n"
        L"Add the current VAT group’s net amount to the running total.\n"
        L"Round the discount for the running total to whole cents.\n"
        L"Update how much of the discount has been allocated.", 0, 1, 1);
}

int verify(HWND window, const std::wstring &output) {
    auto capture = [&](const wchar_t *name) {
        return cf_map_capture(window, (output + L"/" + name + L".bmp").c_str());
    };
    selected_card(window);
    auto hit = cf_map_hit(window, 44, 131);
    if (hit.card != 0 || hit.step != 1 || hit.approval) return 4;
    hit = cf_map_hit(window, 391, 43);
    if (hit.card != 0 || !hit.approval) return 5;
    if (!capture(L"selected-map-card")) return 6;
    cf_map_theme(window, true);
    if (!capture(L"selected-map-card-dark")) return 7;
    cf_map_zoom(window, 44, 131, 1.6f);
    hit = cf_map_hit(window, 44, 131);
    if (hit.card != 0 || hit.step != 1) return 8;
    cf_map_pan(window, -19, 16);
    hit = cf_map_hit(window, 25, 147);
    if (hit.card != 0 || hit.step != 1) return 9;
    if (!capture(L"panned-map-card")) return 10;
    cf_map_pan(window, 19, -16);
    cf_map_zoom(window, 44, 131, 0.625f);
    cf_map_theme(window, false);
    cf_map_begin(window);
    cf_map_add_card(window, 1, card_x, card_y, L"Return the updated invoice", L"italianInvoiceDiscount.ts",
        L"Return the discount positions and updated totals.", 1, 0, -1);
    if (!capture(L"approved-map-card")) return 11;
    cf_map_zoom(window, 0, 0, 0.5f);
    hit = cf_map_hit(window, 24, 45);
    if (hit.card != 1 || hit.step != 0 || !capture(L"sparse-zoomed-out-map")) return 22;
    for (int id = 2; id <= 16; ++id) {
        cf_map_add_card(window, id, 1000.0f + id * 430.0f, card_y, L"Another box", L"invoice.ts",
            L"Show the change.", 0, 0, -1);
    }
    hit = cf_map_hit(window, 24, 45);
    if (hit.card != 1 || hit.step != -1) return 23;
    if (!capture(L"zoomed-out-map")) return 16;
    cf_map_zoom(window, 0, 0, 1.1f);
    if (!capture(L"dense-fading-map")) return 24;
    cf_map_zoom(window, 0, 0, 1.0f / 0.55f);
    cf_map_begin(window);
    cf_map_add_card(window, 1, card_x, card_y, L"Return the updated invoice", L"italianInvoiceDiscount.ts",
        L"Return the discount positions and updated totals.", 1, 0, -1);
    cf_map_place(window, 1, 220, 362);
    selected_card(window);
    cf_map_connect(window, 0, 1);
    SetWindowPos(window, nullptr, 0, 0, 660, 500, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
    if (!capture(L"connected-map")) return 12;
    SetWindowPos(window, nullptr, 0, 0, 700, 136, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
    cf_diff_begin(window);
    cf_diff_row(window, L"67", L" ", L"const totals = collectVatTotals()", 0);
    cf_diff_row(window, L"68", L"−", L"return oldParts.map(eachTax)", 2);
    cf_diff_row(window, L"69", L"+", L"const sign = document.type === 'invoiceCancellation' ? -1 : 1", 1);
    cf_diff_row(window, L"70", L"+", L"if (total * sign <= 0) return []", 1);
    cf_diff_row(window, L"71", L"+", L"const lines: DiscountLine[] = []", 1);
    cf_diff_row(window, L"72", L" ", L"return lines", 0);
    const int tokens[] = {5, 6, 5, 2, 5, 6};
    for (int line = 0; line < 6; ++line) cf_diff_token(window, line, 0, tokens[line], 0);
    cf_diff_focus(window, 3);
    auto text = cf_diff_hit(window, 82, 64);
    if (text.row != 3 || text.column != 2) return 13;
    if (!capture(L"diff")) return 14;
    cf_diff_select(window, 2, 6, 4, 5);
    if (!capture(L"diff-selection")) return 15;
    if (cf_diff_scrollbar_at(window, 695, 80) || cf_diff_scrollbar_at(window, 50, 132))
        return 17;

    cf_diff_begin(window);
    const std::wstring long_line(230, L'x');
    for (int line = 0; line < 60; ++line)
        cf_diff_row(window, L"67", L"+", long_line.c_str(), 1);
    if (!capture(L"scrollable-diff")) return 18;
    const auto first = cf_diff_hit(window, 82, 12);
    if (cf_diff_scrollbar_at(window, 695, 80) != 1 || cf_diff_scrollbar_at(window, 50, 132) != 2)
        return 19;
    cf_diff_drag_scrollbar(window, 1, 0, true);
    cf_diff_drag_scrollbar(window, 1, 120, false);
    cf_diff_drag_scrollbar(window, 2, 0, true);
    cf_diff_drag_scrollbar(window, 2, 684, false);
    const auto last = cf_diff_hit(window, 82, 12);
    if (last.row < 50 || last.row <= first.row || last.column <= first.column + 70)
        return 20;
    cf_diff_scroll(window, -10000, -10000);
    const auto normal = cf_diff_hit(window, 120, 45);
    cf_diff_set_font_size(window, 22);
    const auto large = cf_diff_hit(window, 120, 45);
    if (large.row >= normal.row || large.column >= normal.column) return 21;
    return 0;
}

void benchmark(HWND window) {
    cf_map_begin(window);
    constexpr int columns = 18, rows = 32;
    for (int row = 0; row < rows; ++row) {
        for (int col = 0; col < columns; ++col) {
            const int id = row * columns + col;
            cf_map_add_card(window, id, col * 431.0f + 24, row * 186.0f + 22,
                L"Prepare the invoice", L"italianInvoiceDiscount.ts",
                L"Collect the net amounts.\nBuild each output position.\nReturn the updated invoice.", id % 3 == 0, id == 0, 1);
            if (row > 0) cf_map_connect(window, id - columns, id);
        }
    }
    auto display = GetDC(window);
    const auto refresh = GetDeviceCaps(display, VREFRESH);
    ReleaseDC(window, display);
    std::vector<double> samples;
    samples.reserve(120);
    cf_map_zoom(window, 0, 0, 0.4f);
    for (int frame = 0; frame < 135; ++frame) {
        const auto begin = std::chrono::steady_clock::now();
        cf_map_pan(window, (frame < 70 ? -1 : 1) * 14, (frame < 70 ? -1 : 1) * 7);
        UpdateWindow(window);
        const auto end = std::chrono::steady_clock::now();
        if (frame >= 15) samples.push_back(std::chrono::duration<double, std::milli>(end - begin).count());
    }
    std::sort(samples.begin(), samples.end());
    std::printf("576 cards, %d Hz display, 120 frames, present included: median %.2f ms, p95 %.2f ms.\n", refresh,
        samples[samples.size() / 2], samples[samples.size() * 95 / 100]);
}
} // namespace

int wmain(int argc, wchar_t **argv) {
    if (argc != 2 && argc != 3 && argc != 5) return 1;
    const bool perf = argc >= 3 && std::wcscmp(argv[2], L"--benchmark") == 0;
    if (argc >= 3 && !perf) return 1;
    const int bench_width = argc == 5 ? _wtoi(argv[3]) : 1390;
    const int bench_height = argc == 5 ? _wtoi(argv[4]) : 840;
    if (perf && (bench_width < 200 || bench_height < 200 || bench_width > 7680 || bench_height > 4320)) return 1;
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_UNAWARE);
    WNDCLASSW cls{};
    cls.hInstance = GetModuleHandleW(nullptr);
    cls.lpfnWndProc = DefWindowProcW;
    cls.lpszClassName = L"Code Flow render test";
    RegisterClassW(&cls);
    HWND window = CreateWindowExW(WS_EX_TOOLWINDOW, cls.lpszClassName, cls.lpszClassName,
        WS_POPUP, 60, 60, perf ? bench_width : width, perf ? bench_height : height,
        nullptr, nullptr, cls.hInstance, nullptr);
    if (!window) return 2;
    if (!cf_map_attach(window)) return 3;
    std::printf("Graphics device: %s\n", SUCCEEDED(cf_map_device(window)) ? "Direct3D 11 hardware" : "Direct3D 11 WARP");
    int result = 0;
    if (perf) {
        ShowWindow(window, SW_SHOWNOACTIVATE);
        benchmark(window);
    } else {
        result = verify(window, argv[1]);
    }
    DestroyWindow(window);
    return result;
}
