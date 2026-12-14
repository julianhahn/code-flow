#include "map-renderer.h"
#include "palette.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <cwctype>
#include <commctrl.h>
#include <d2d1_1.h>
#include <d3d11.h>
#include <dwrite.h>
#include <dxgi1_2.h>
#include <limits>
#include <memory>
#include <map>
#include <string>
#include <unordered_map>
#include <vector>
#include <wrl/client.h>

using Microsoft::WRL::ComPtr;
using D2D1::ColorF;
using D2D1::Matrix3x2F;
using D2D1::Point2F;
using D2D1::RectF;
using D2D1::RoundedRect;

namespace {
constexpr UINT_PTR subclass_id = 1;

struct Layout {
    ComPtr<IDWriteTextLayout> text;
    float height = 0;
};

struct Card {
    int id;
    float x, y;
    Layout title, path;
    std::vector<Layout> steps;
    bool approved;
    bool selected;
    int active;
    bool evidence = false;
    bool chosen = false;
    std::vector<wchar_t> signs;
    int folder = 0, file_status = 0;
    float folder_width = 28;
    Layout summary{};
    std::vector<std::pair<int, Layout>> findings{};
    float width() const {
        return folder ? folder_width : design::cardWidth;
    }
    float height() const {
        if (folder) return 26.0f;
        float height = evidence ? 48.0f : design::cardHeader + 6.0f;
        height += summary.height;
        for (const auto &finding : findings) height += finding.second.height;
        for (const auto &step : steps) height += step.height;
        return height;
    }
    D2D1_RECT_F bounds() const {
        return RectF(x, y, x + width(), y + height());
    }
};

constexpr float default_code_size = 13.0f;
constexpr float code_gutter = 68.0f;
constexpr float code_top = 4.0f;
constexpr float scroll_track = 12.0f;

struct Scrollbars {
    D2D1_SIZE_F content_view;
    float max_x, max_y;
};

struct Token {
    DWRITE_TEXT_RANGE range;
    int kind;
};

struct DiffRow {
    std::wstring number_value, sign_value, value;
    Layout number, sign, text;
    int kind;
    std::vector<Token> tokens;
};

struct Edge {
    int from, to;
    int kind = 0, anchor = -1;
    Layout caption;
    std::wstring label{};
    bool shared_call = false;
    int return_lane = 0, return_count = 1;
    float caption_inset() const {
        return return_count > 1 ? 24 + return_count * 10 : 24 + (anchor < 0 ? 0 : (anchor % 5) * 5);
    }
};

bool contains(D2D1_RECT_F rect, float x, float y) {
    return x >= rect.left && x < rect.right && y >= rect.top && y < rect.bottom;
}

struct Renderer {
    explicit Renderer(HWND window) : window(window) {}

    HWND window;
    HRESULT hardware = E_FAIL;
    float dpi = 96.0f;
    float zoom = 1.0f, offset_x = 0.0f, offset_y = 0.0f;
    UINT width = 0, height = 0;
    bool dark = false;
    UINT grid_size = 0;
    float grid_dpi = 0;
    bool diff_mode = false;
    bool full_connections = false;
    int diff_focus = -1;
    std::wstring selected_word;
    int match_row = -1, match_first = 0, match_last = 0;
    size_t widest_code_row = 0;
    float code_size = default_code_size, scroll_x = 0, scroll_y = 0;
    float code_height() const { return code_size + 5.0f; }
    float scrollbar_grab = 0;
    TextHit selection_start{-1, 0}, selection_end{-1, 0};
    ComPtr<ID3D11Device> graphics;
    ComPtr<ID3D11DeviceContext> immediate;
    ComPtr<IDXGISwapChain1> swap;
    ComPtr<ID2D1Factory1> factory;
    ComPtr<ID2D1DeviceContext> context;
    ComPtr<ID2D1Bitmap1> target;
    ComPtr<ID2D1SolidColorBrush> brush;
    ComPtr<ID2D1StrokeStyle> dashed;
    ComPtr<ID2D1BitmapBrush> background;
    ComPtr<IDWriteFactory> fonts;
    ComPtr<IDWriteTextFormat> title_format, body_format, meta_format, code_format, diff_format, gutter_format, sign_format;
    std::vector<Card> cards;
    static constexpr size_t dense_map = 16;
    size_t box_count = 0;

    float detail_opacity(const Card &card) const {
        constexpr float fade_start = 0.60f, fade_end = 0.50f;
        if (card.selected || box_count < dense_map) return 1.0f;
        return std::clamp((zoom - fade_end) / (fade_start - fade_end), 0.0f, 1.0f);
    }

    bool show_evidence_header() const {
        return evidence_title.text && (box_count < dense_map || zoom >= 0.47f);
    }
    Layout evidence_title, evidence_summary, evidence_action;
    float evidence_x = 0, evidence_y = 0;
    int evidence_count = 0;
    std::vector<Edge> edges;
    std::unordered_map<int, std::vector<size_t>> incoming_calls;
    std::unordered_map<int, std::vector<size_t>> return_routes;
    std::vector<DiffRow> code_rows;
    std::unordered_map<unsigned, ComPtr<ID2D1SolidColorBrush>> colors;
    std::unordered_map<int, size_t> by_id;

    HRESULT setup() {
        const UINT flags = D3D11_CREATE_DEVICE_BGRA_SUPPORT;
        wchar_t warp[2]{};
        if (GetEnvironmentVariableW(L"CODE_FLOW_TEST_WARP", warp, 2) != 1 || warp[0] != L'1')
            hardware = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr,
                flags, nullptr, 0, D3D11_SDK_VERSION, &graphics, nullptr, &immediate);
        if (FAILED(hardware)) {
            HRESULT hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr,
                flags, nullptr, 0, D3D11_SDK_VERSION, &graphics, nullptr, &immediate);
            if (FAILED(hr)) return hr;
        }
        ComPtr<IDXGIDevice> adapter_device;
        ComPtr<IDXGIAdapter> adapter;
        ComPtr<IDXGIFactory2> dxgi;
        HRESULT hr;
        if (FAILED(hr = graphics.As(&adapter_device)) ||
            FAILED(hr = adapter_device->GetAdapter(&adapter)) ||
            FAILED(hr = adapter->GetParent(IID_PPV_ARGS(&dxgi)))) return hr;

        DXGI_SWAP_CHAIN_DESC1 descriptor{};
        descriptor.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        descriptor.SampleDesc.Count = 1;
        descriptor.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        descriptor.BufferCount = 2;
        descriptor.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
        descriptor.AlphaMode = DXGI_ALPHA_MODE_IGNORE;
        if (FAILED(hr = dxgi->CreateSwapChainForHwnd(graphics.Get(), window,
                &descriptor, nullptr, nullptr, &swap))) return hr;
        dxgi->MakeWindowAssociation(window, DXGI_MWA_NO_ALT_ENTER);

        ComPtr<ID2D1Device> drawing;
        if (FAILED(hr = D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED,
                 __uuidof(ID2D1Factory1), nullptr, reinterpret_cast<void **>(factory.GetAddressOf()))) ||
            FAILED(hr = factory->CreateDevice(adapter_device.Get(), &drawing)) ||
            FAILED(hr = drawing->CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE, &context)) ||
            FAILED(hr = context->CreateSolidColorBrush(ColorF(0), &brush))) return hr;
        context->SetUnitMode(D2D1_UNIT_MODE_DIPS);
        context->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
        if (!fonts) {
            if (FAILED(hr = DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory),
                    reinterpret_cast<IUnknown **>(fonts.GetAddressOf()))) ||
                FAILED(hr = make_format(design::titleSize, DWRITE_FONT_WEIGHT_BOLD, &title_format)) ||
                FAILED(hr = make_format(design::metaSize, DWRITE_FONT_WEIGHT_NORMAL, &meta_format)) ||
                FAILED(hr = make_format(design::bodySize, DWRITE_FONT_WEIGHT_NORMAL, &body_format)) ||
                FAILED(hr = make_format(default_code_size, DWRITE_FONT_WEIGHT_NORMAL, &code_format, L"Consolas")) ||
                FAILED(hr = set_code_formats(code_size))) return hr;
        }
        body_format->SetWordWrapping(DWRITE_WORD_WRAPPING_WRAP);
        body_format->SetLineSpacing(DWRITE_LINE_SPACING_METHOD_UNIFORM, 19.0f, 15.0f);
        const auto hr_resize = resize();
        if (SUCCEEDED(hr_resize)) repaint_tokens();
        return hr_resize;
    }

    HRESULT make_format(float size, DWRITE_FONT_WEIGHT weight, IDWriteTextFormat **format, LPCWSTR family = design::fontFamily) {
        HRESULT hr = fonts->CreateTextFormat(family, nullptr, weight,
            DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, size, L"", format);
        if (FAILED(hr)) return hr;
        (*format)->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
        (*format)->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        DWRITE_TRIMMING trimming{DWRITE_TRIMMING_GRANULARITY_CHARACTER, 0, 0};
        ComPtr<IDWriteInlineObject> ellipsis;
        if (SUCCEEDED(fonts->CreateEllipsisTrimmingSign(*format, &ellipsis))) {
            (*format)->SetTrimming(&trimming, ellipsis.Get());
        }
        return S_OK;
    }

    HRESULT set_code_formats(float size) {
        ComPtr<IDWriteTextFormat> text, gutter, sign;
        HRESULT hr;
        if (FAILED(hr = make_format(size, DWRITE_FONT_WEIGHT_NORMAL, &text, L"Consolas")) ||
            FAILED(hr = make_format(size - 1, DWRITE_FONT_WEIGHT_NORMAL, &gutter, L"Consolas")) ||
            FAILED(hr = make_format(size - 1, DWRITE_FONT_WEIGHT_NORMAL, &sign, L"Consolas"))) return hr;
        gutter->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_TRAILING);
        sign->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_CENTER);
        diff_format = std::move(text);
        gutter_format = std::move(gutter);
        sign_format = std::move(sign);
        return S_OK;
    }

    void update_code_size(float size) {
        size = std::clamp(size, 8.0f, 24.0f);
        if (size == code_size || FAILED(set_code_formats(size))) return;
        const float former_size = code_size, former_height = code_height();
        code_size = size;
        scroll_y *= code_height() / former_height;
        scroll_x *= code_size / former_size;
        for (auto &row : code_rows) {
            row.number = {};
            row.sign = {};
            row.text = {};
        }
        clamp_diff();
    }

    Layout layout(const std::wstring &value, IDWriteTextFormat *format, float max_width, float row_height, bool wrap = false) {
        Layout layout;
        fonts->CreateTextLayout(value.c_str(), static_cast<UINT32>(value.size()), format,
            max_width, row_height, &layout.text);
        layout.height = row_height;
        if (wrap && layout.text) {
            DWRITE_TEXT_METRICS metrics{};
            if (SUCCEEDED(layout.text->GetMetrics(&metrics))) {
                layout.height = std::max(row_height, metrics.lineCount * 19.0f + 13.0f);
                layout.text->SetMaxHeight(layout.height);
            }
        }
        return layout;
    }

    const design::Palette &palette() const { return dark ? design::dark : design::light; }
    float dip(float value) const { return value * 96.0f / dpi; }
    D2D1_SIZE_F viewport() const { return D2D1::SizeF(dip(width), dip(height)); }

    HRESULT resize() {
        RECT client;
        GetClientRect(window, &client);
        float new_dpi = static_cast<float>(GetDpiForWindow(window));
        UINT new_width = static_cast<UINT>(std::max(0L, client.right));
        UINT new_height = static_cast<UINT>(std::max(0L, client.bottom));
        if (new_width == 0 || new_height == 0) return S_FALSE;
        if (target && width == new_width && height == new_height && dpi == new_dpi) return S_OK;
        dpi = new_dpi;
        context->SetTarget(nullptr);
        target.Reset();
        immediate->ClearState();
        immediate->Flush();
        HRESULT hr = swap->ResizeBuffers(0, new_width, new_height, DXGI_FORMAT_UNKNOWN, 0);
        if (FAILED(hr)) return hr;
        ComPtr<IDXGISurface> surface;
        if (FAILED(hr = swap->GetBuffer(0, IID_PPV_ARGS(&surface)))) return hr;
        auto properties = D2D1::BitmapProperties1(
            D2D1_BITMAP_OPTIONS_TARGET | D2D1_BITMAP_OPTIONS_CANNOT_DRAW,
            D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE_IGNORE), dpi, dpi);
        hr = context->CreateBitmapFromDxgiSurface(surface.Get(), &properties, &target);
        if (FAILED(hr)) return hr;
        context->SetTarget(target.Get());
        context->SetDpi(dpi, dpi);
        width = new_width;
        height = new_height;
        return S_OK;
    }

    void reset_device() {
        if (context) context->SetTarget(nullptr);
        background.Reset();
        colors.clear();
        target.Reset();
        brush.Reset();
        dashed.Reset();
        context.Reset();
        factory.Reset();
        swap.Reset();
        immediate.Reset();
        graphics.Reset();
    }

    bool tile(UINT size) {
        // Match the tile to the device pixel grid. Resampling a single-pixel
        // dot at fractional zoom can otherwise leave seams across the viewport.
        if (background && grid_size == size && grid_dpi == dpi) return true;
        background.Reset();
        std::vector<UINT32> pixels(size * size, 0);
        const auto color = palette().dots;
        pixels[(size / 2) * size + size / 2] = (color & 0x00ffffff) | 0xff000000;
        ComPtr<ID2D1Bitmap> bitmap;
        HRESULT hr = context->CreateBitmap(D2D1::SizeU(size, size), pixels.data(), size * sizeof(UINT32),
            D2D1::BitmapProperties(D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,
                D2D1_ALPHA_MODE_PREMULTIPLIED), dpi, dpi), &bitmap);
        if (FAILED(hr)) return false;
        hr = context->CreateBitmapBrush(bitmap.Get(),
            D2D1::BitmapBrushProperties(D2D1_EXTEND_MODE_WRAP, D2D1_EXTEND_MODE_WRAP,
                D2D1_BITMAP_INTERPOLATION_MODE_NEAREST_NEIGHBOR), &background);
        if (FAILED(hr)) return false;
        grid_size = size;
        grid_dpi = dpi;
        return true;
    }

    ID2D1SolidColorBrush *color(unsigned rgb) {
        auto &paint = colors[rgb];
        if (!paint) context->CreateSolidColorBrush(ColorF(rgb), &paint);
        if (paint) return paint.Get();
        brush->SetColor(ColorF(rgb));
        return brush.Get();
    }

    void text(const Layout &layout, float x, float y, unsigned rgb, float opacity = 1.0f) {
        if (!layout.text || opacity <= 0.0f) return;
        auto paint = color(rgb);
        paint->SetOpacity(opacity);
        context->DrawTextLayout(Point2F(x, y), layout.text.Get(), paint, D2D1_DRAW_TEXT_OPTIONS_CLIP);
        paint->SetOpacity(1.0f);
    }

    void approval_mark(const Card &card, float x, float y) {
        const auto &p = palette();
        auto check = RoundedRect(RectF(x + 0.5f, y + 0.5f, x + 15.5f, y + 15.5f), 4, 4);
        context->FillRoundedRectangle(check, color(card.approved ? p.action : p.canvas));
        context->DrawRoundedRectangle(check, color(card.selected ? 0xffffff : card.approved ? p.action : 0x8295a9), 1);
        if (!card.approved) return;
        auto white = color(0xffffff);
        context->DrawLine(Point2F(x + 4, y + 8), Point2F(x + 7, y + 11), white, 2);
        context->DrawLine(Point2F(x + 7, y + 11), Point2F(x + 12, y + 5), white, 2);
    }

    unsigned file_color(const Card &card) const {
        switch (card.file_status) {
            case 'A': return dark ? 0x8AD5A0 : 0x226338;
            case 'D': return dark ? 0xFFA2A2 : 0xA13636;
            default: return palette().muted;
        }
    }

    void draw_evidence(const Card &card) {
        const auto &p = palette();
        const auto r = card.bounds();
        auto panel = RoundedRect(RectF(r.left + 0.5f, r.top + 0.5f, r.right - 0.5f, r.bottom - 0.5f), 8, 8);
        context->FillRoundedRectangle(panel, color(p.panel));
        context->DrawRoundedRectangle(panel, color(card.selected || card.chosen ? p.accent : p.line), card.selected ? 2 : 1);
        if (card.file_status) {
            context->FillRectangle(RectF(r.left + 1, r.top + 3, r.right - 1, r.top + 34),
                color(card.file_status == 'A' ? p.inserted : card.file_status == 'D' ? p.deleted : p.canvas));
            text(card.title, r.left + 12, r.top + 5, file_color(card));
        } else {
            auto select = D2D1::Ellipse(Point2F(r.left + 16, r.top + 17), 6, 6);
            context->DrawEllipse(select, color(card.chosen ? p.accent : p.muted), 1.5f);
            if (card.chosen) context->FillEllipse(D2D1::Ellipse(select.point, 3.5f, 3.5f), color(p.accent));
            text(card.title, r.left + 28, r.top + 5, p.ink);
        }
        approval_mark(card, r.right - 26, r.top + 9);
        const float opacity = detail_opacity(card);
        if (opacity <= 0.0f) return;
        context->FillRectangle(RectF(r.left + 1, r.top + 34, r.right - 1, r.bottom - 8), color(p.canvas));
        float y = r.top + 38;
        for (size_t i = 0; i < card.steps.size(); i++) {
            const auto sign = card.signs[i];
            if (sign == L'+' || sign == L'-') {
                context->FillRectangle(RectF(r.left + 1, y, r.right - 1, y + card.steps[i].height),
                    color(sign == L'+' ? p.inserted : p.deleted));
            }
            text(card.steps[i], r.left + 12, y, p.ink, opacity);
            y += card.steps[i].height;
        }
    }

    void draw_evidence_header() {
        if (!show_evidence_header()) return;
        const auto &p = palette();
        text(evidence_title, evidence_x, evidence_y, p.ink);
        text(evidence_summary, evidence_x, evidence_y + 43, p.muted);
        auto button = RoundedRect(RectF(evidence_x + 235, evidence_y, evidence_x + 386, evidence_y + 36), 6, 6);
        context->FillRoundedRectangle(button, color(evidence_count ? p.selected : p.panel));
        context->DrawRoundedRectangle(button, color(p.line), 1);
        text(evidence_action, evidence_x + 248, evidence_y + 1, evidence_count ? p.accent : p.muted);
    }

    void draw_card(const Card &card) {
        if (card.folder) {
            const auto &p = palette();
            const auto rect = card.bounds();
            context->FillRoundedRectangle(RoundedRect(rect, 4, 4), color(p.panel));
            text(card.title, rect.left + 8, rect.top + 4, card.folder == 2 ? p.ink : p.muted);
            return;
        }
        if (card.evidence) {
            draw_evidence(card);
            return;
        }
        const auto &p = palette();
        const auto rect = card.bounds();
        auto outline = RoundedRect(rect, design::cardRadius, design::cardRadius);
        context->FillRoundedRectangle(outline, color(p.panel));
        if (card.approved || card.selected) {
            const auto header_fill = card.selected ? p.action : p.check;
            // Round the top corners, then fill the lower part of the header.
            const auto header = RectF(rect.left + 1, rect.top + 1, rect.right - 1,
                rect.top + design::cardHeader);
            context->FillRoundedRectangle(RoundedRect(header, design::cardRadius, design::cardRadius), color(header_fill));
            context->FillRectangle(RectF(header.left, header.top + design::cardRadius, header.right, header.bottom), color(header_fill));
        }
        const float thickness = card.selected ? 3.0f : 1.0f;
        const float half = thickness / 2;
        outline.rect = RectF(rect.left + half, rect.top + half, rect.right - half, rect.bottom - half);
        context->DrawRoundedRectangle(outline, color(card.selected ? p.accent : p.line), thickness);
        text(card.title, rect.left + 1 + design::cardInset, rect.top + 8.5f, card.selected ? 0xffffff : p.ink);
        const float opacity = detail_opacity(card);
        text(card.path, rect.left + 1 + design::cardInset, rect.top + 32.5f, card.selected ? 0xffffff : p.muted, opacity);
        approval_mark(card, rect.right - 1 - design::cardInset - 16, rect.top + 11);
        if (opacity <= 0.0f) return;
        float top = rect.top + design::cardHeader;
        if (card.summary.text) {
            context->FillRectangle(RectF(rect.left + 2, top, rect.right - 2, top + card.summary.height), color(p.canvas));
            text(card.summary, rect.left + 13, top, p.ink, opacity);
            top += card.summary.height;
        }
        for (size_t step = 0; step < card.steps.size(); ++step) {
            const float height = card.steps[step].height;
            if (card.selected && card.active == static_cast<int>(step)) {
                auto bounds = RectF(rect.left + 6, top, rect.right - 6, top + height);
                context->FillRoundedRectangle(RoundedRect(bounds, 5, 5), color(p.selected));
                context->FillRoundedRectangle(RoundedRect(RectF(bounds.left, bounds.top, bounds.left + 4, bounds.bottom), 2, 2), color(p.marker));
            }
            text(card.steps[step], rect.left + 13, top, p.ink, opacity);
            top += height;
        }
        for (const auto &finding : card.findings) {
            const auto bottom = top + finding.second.height;
            context->FillRectangle(RectF(rect.left + 2, top, rect.right - 2, bottom), color(0x21252b));
            context->FillRectangle(RectF(rect.left + 2, top, rect.left + 6, bottom), color(p.marker));
            text(finding.second, rect.left + 13, top, 0xfffefa, opacity);
            top = bottom;
        }
    }

    void draw_edge(const Edge &edge, const Card &from, const Card &to) {
        auto source = from.bounds(), end = to.bounds();
        if (from.folder) {
            const auto corner = Point2F(from.x + 12, to.y + 13);
            const auto wire = color(file_color(to));
            context->DrawLine(Point2F(corner.x, source.bottom), corner, wire, 1.25f);
            context->DrawLine(corner, Point2F(to.x, corner.y), wire, 1.25f);
            return;
        }
        if (full_connections || edge.kind != 0 || edge.anchor >= 0) {
            draw_route(edge, from, to);
            return;
        }
        float x = from.x + design::cardWidth / 2;
        float dest = to.x + design::cardWidth / 2;
        float level = (source.bottom + end.top) / 2;
        auto wire = color(palette().connection);
        context->DrawLine(Point2F(x, source.bottom), Point2F(x, level), wire, 1.75f);
        context->DrawLine(Point2F(x, level), Point2F(dest, level), wire, 1.75f);
        context->DrawLine(Point2F(dest, level), Point2F(dest, end.top), wire, 1.75f);
        context->DrawLine(Point2F(dest - 4, end.top - 5), Point2F(dest, end.top), wire, 1.75f);
        context->DrawLine(Point2F(dest + 4, end.top - 5), Point2F(dest, end.top), wire, 1.75f);
    }

    static float call_rail(const Card &from, const Edge &edge) {
        return from.bounds().right + 17 + (edge.anchor % 5) * 5;
    }

    void draw_shared_calls() {
        for (const auto &[id, indices] : incoming_calls) {
            const auto &first = edges[indices.front()];
            if (!first.shared_call) continue;
            const auto &target = cards[by_id.at(id)];
            const float x = target.x + target.width() * .5f, y = target.y - 28;
            float left = x, right = x, active = x;
            for (auto index : indices) {
                const auto &edge = edges[index];
                const auto &source = cards[by_id.at(edge.from)];
                const float rail = call_rail(source, edge);
                left = std::min(left, rail);
                right = std::max(right, rail);
                if (source.selected && edge.anchor == source.active) active = rail;
            }
            const auto &p = palette();
            context->DrawLine(Point2F(left, y), Point2F(right, y), color(p.connection), 1.65f);
            const auto ink = active != x ? p.accent : p.connection;
            const float weight = active != x ? 2.75f : 1.65f;
            auto wire = color(ink);
            if (active != x) context->DrawLine(Point2F(active, y), Point2F(x, y), wire, weight);
            const auto tip = Point2F(x, target.y);
            context->DrawLine(Point2F(x, y), tip, wire, weight);
            for (float dx : {-4.f, 4.f})
                context->DrawLine(tip, Point2F(x + dx, target.y - 6), wire, weight);
            text(first.caption, x + 8, y + 3, ink);
        }
    }

    void draw_route(const Edge &edge, const Card &from, const Card &to) {
        const auto source = from.bounds(), target = to.bounds();
        const bool returning = edge.kind == 1 || edge.kind == 3;
        const bool side = edge.kind >= 2 && std::abs(from.y - to.y) < 70;
        const bool right = to.x > from.x;
        const bool outlet = edge.anchor >= 0 &&
            edge.anchor < static_cast<int>(from.steps.size());
        float anchor_y = source.top + design::cardHeader + from.summary.height;
        if (outlet) {
            for (int step = 0; step < edge.anchor; ++step) anchor_y += from.steps[step].height;
            anchor_y += from.steps[edge.anchor].height * .5f;
        }
        if (edge.shared_call) {
            const float rail = call_rail(from, edge);
            const bool active = from.selected && edge.anchor == from.active;
            auto wire = color(active ? palette().accent : palette().connection);
            const float weight = active ? 2.75f : 1.65f;
            auto corner = Point2F(rail, anchor_y);
            context->DrawLine(Point2F(source.right, anchor_y), corner, wire, weight);
            context->DrawLine(corner, Point2F(rail, target.top - 28), wire, weight);
            return;
        }
        std::array<D2D1_POINT_2F, 5> points{};
        size_t length = 4;
        D2D1_POINT_2F caption;
        if (side) {
            const float a = right ? source.right : source.left;
            const float b = right ? target.left : target.right;
            const float y = outlet ? anchor_y : source.top + (returning ? 35 : 22);
            const float end = target.top + (returning ? 35 : 22);
            const float rail = (a + b) * .5f;
            points = {Point2F(a, y), Point2F(rail, y), Point2F(rail, end), Point2F(b, end)};
            caption = Point2F(std::min(a, b) + 8, std::min(y, end) - 19);
        } else if (target.top > source.top) {
            const float x = outlet ? source.right : (source.left + source.right) * .5f;
            const float y = outlet ? anchor_y : source.bottom;
            const float rail = outlet ? x + 17 + (edge.anchor % 5) * 5 : x;
            const float b = target.left + target.right;
            const float level = (source.bottom + target.top) * .5f;
            points = {Point2F(x, y), Point2F(rail, y), Point2F(rail, level),
                Point2F(b * .5f, level), Point2F(b * .5f, target.top)};
            length = 5;
            caption = Point2F(std::min(rail, b * .5f) + 8, level - 19);
        } else {
            const float a = source.right;
            const float b = target.right;
            const float y = outlet ? anchor_y : source.top + 31;
            const int count = edge.return_count;
            const int lane = edge.return_lane;
            const float pitch = count > 1 ? std::min(36.f, (to.height() - 42.f) / (count - 1)) : 0;
            const float end = target.top + (count > 1 ? 30.f : 34.f) + (count - 1 - lane) * pitch;
            const float rail = std::max(a, b) + (count > 1 ? 20 + lane * 10 : 15 + (edge.anchor < 0 ? 0 : (edge.anchor % 5) * 5));
            points = {Point2F(a, y), Point2F(rail, y), Point2F(rail, end), Point2F(b, end)};
            caption = Point2F(b + edge.caption_inset(), end - 9);
        }
        if (returning && !dashed)
            factory->CreateStrokeStyle(D2D1::StrokeStyleProperties(D2D1_CAP_STYLE_FLAT, D2D1_CAP_STYLE_FLAT,
                D2D1_CAP_STYLE_FLAT, D2D1_LINE_JOIN_ROUND, 10.0f, D2D1_DASH_STYLE_DASH),
                nullptr, 0, &dashed);
        const auto &p = palette();
        const auto ink = returning ? p.returnEdge : from.selected ? p.accent : p.connection;
        auto wire = color(ink);
        const float thickness = from.selected && edge.anchor == from.active ? 2.75f : 1.65f;
        for (size_t i = 1; i < length; ++i)
            context->DrawLine(points[i - 1], points[i], wire, thickness, returning ? dashed.Get() : nullptr);
        auto end = points[length - 1];
        auto previous = points[length - 2];
        const float angle = std::atan2(end.y - previous.y, end.x - previous.x);
        for (float turn : {-0.48f, 0.48f})
            context->DrawLine(end, Point2F(end.x - 7 * std::cos(angle + turn),
                end.y - 7 * std::sin(angle + turn)), wire, thickness);
        if ((full_connections || edge.anchor >= 0 || returning) && edge.caption.text) text(edge.caption, caption.x, caption.y, ink);
    }

    unsigned token_color(int kind) const {
        switch (kind) {
        case 0: return dark ? 0xc99be8 : 0x8547a5;
        case 1: return dark ? 0x80beff : 0x00539f;
        case 2: return dark ? 0x92cf86 : 0x346525;
        case 3: return dark ? 0xf2bc86 : 0x82400e;
        case 4: return dark ? 0xb7c8db : 0x4c5c71;
        default: return dark ? 0x8dd8dc : 0x006970;
        }
    }

    void paint_token(DiffRow &row, const Token &token) {
        if (!row.text.text) return;
        row.text.text->SetDrawingEffect(color(token_color(token.kind)), token.range);
        if (token.kind == 1) row.text.text->SetFontWeight(DWRITE_FONT_WEIGHT_BOLD, token.range);
    }

    void repaint_tokens() {
        for (auto &row : code_rows) {
            for (const auto &token : row.tokens) paint_token(row, token);
        }
    }

    void prepare_row(DiffRow &row) {
        if (row.text.text) return;
        row.number = layout(row.number_value, gutter_format.Get(), 44, code_height());
        row.sign = layout(row.sign_value, sign_format.Get(), 24, code_height());
        row.text = layout(row.value, diff_format.Get(), 32768, code_height());
        if (row.kind == 3 && row.text.text)
            row.text.text->SetFontWeight(DWRITE_FONT_WEIGHT_BOLD, {0, static_cast<UINT32>(row.value.size())});
        for (const auto &token : row.tokens) paint_token(row, token);
    }

    Scrollbars diff_scrollbars(D2D1_SIZE_F view) const {
        const float total_y = code_rows.empty() ? 0 : code_rows.size() * code_height() + 2 * code_top;
        const float total_x = widest_code_row * (8.0f * code_size / default_code_size) + code_gutter;
        bool vertical = total_y > view.height;
        const bool horizontal = total_x > view.width - (vertical ? scroll_track : 0);
        if (horizontal) view.height = std::max(0.0f, view.height - scroll_track);
        vertical = total_y > view.height;
        if (vertical) view.width = std::max(0.0f, view.width - scroll_track);
        return {view, horizontal ? std::max(0.0f, total_x - view.width) : 0.0f,
            vertical ? std::max(0.0f, total_y - view.height) : 0.0f};
    }

    void clamp_diff() {
        const auto bars = diff_scrollbars(viewport());
        scroll_y = std::clamp(scroll_y, 0.0f, bars.max_y);
        scroll_x = std::clamp(scroll_x, 0.0f, bars.max_x);
    }

    float thumb_length(float extent, float maximum) const {
        if (extent <= 0) return 0;
        return std::min(extent, std::max(28.0f, extent * extent / (extent + maximum)));
    }

    float thumb_start(float extent, float maximum, float scroll) const {
        return (extent - thumb_length(extent, maximum)) * scroll / maximum;
    }

    void paint_diff_scrollbars(const Scrollbars &bars, D2D1_SIZE_F size) {
        const auto &p = palette();
        const auto view = bars.content_view;
        constexpr float inset = 3.0f;
        const auto thumb = dark ? 0x7d8ca0u : 0x8c9fb4u;
        if (bars.max_x > 0) {
            context->FillRectangle(RectF(0, view.height, size.width, size.height), color(p.canvas));
            const float start = thumb_start(view.width, bars.max_x, scroll_x);
            const float end = start + thumb_length(view.width, bars.max_x);
            context->FillRoundedRectangle(RoundedRect(RectF(start, view.height + inset,
                end, size.height - inset), 3, 3), color(thumb));
        }
        if (bars.max_y > 0) {
            context->FillRectangle(RectF(view.width, 0, size.width, view.height), color(p.canvas));
            const float start = thumb_start(view.height, bars.max_y, scroll_y);
            const float end = start + thumb_length(view.height, bars.max_y);
            context->FillRoundedRectangle(RoundedRect(RectF(view.width + inset, start,
                size.width - inset, end), 3, 3), color(thumb));
        }
    }

    bool move_diff_scrollbar(bool vertical, float cursor, bool begin) {
        const auto bars = diff_scrollbars(viewport());
        const float limit = vertical ? bars.max_y : bars.max_x;
        const float extent = vertical ? bars.content_view.height : bars.content_view.width;
        const float length = thumb_length(extent, limit);
        if (limit <= 0 || extent <= length) return false;
        float &scroll = vertical ? scroll_y : scroll_x;
        if (begin) {
            const float start = thumb_start(extent, limit, scroll);
            scrollbar_grab = cursor >= start && cursor <= start + length ? cursor - start : length * .5f;
        }
        scroll = std::clamp((cursor - scrollbar_grab) / (extent - length), 0.0f, 1.0f) * limit;
        return true;
    }

    float position(const DiffRow &row, int column) const {
        if (column < 0) return 1e6f;
        FLOAT x = 0, y = 0;
        DWRITE_HIT_TEST_METRICS metrics{};
        if (row.text.text) row.text.text->HitTestTextPosition(column, false, &x, &y, &metrics);
        return x;
    }

    void draw_diff(D2D1_SIZE_F window_size) {
        const auto &p = palette();
        clamp_diff();
        const auto bars = diff_scrollbars(window_size);
        const auto size = bars.content_view;
        const float code_height = this->code_height();
        context->Clear(ColorF(p.panel));
        context->PushAxisAlignedClip(RectF(0, 0, size.width, size.height), D2D1_ANTIALIAS_MODE_ALIASED);
        const int first = std::max(0, static_cast<int>(std::floor((scroll_y - code_top) / code_height)));
        const int end = std::min(static_cast<int>(code_rows.size()),
            static_cast<int>(std::ceil((scroll_y + size.height - code_top) / code_height)));
        for (int line = first; line < end; ++line) {
            auto &row = code_rows[line];
            prepare_row(row);
            const float top = code_top + line * code_height - scroll_y;
            const auto background = line == diff_focus ? p.focusedLine
                : row.kind == 1 ? p.inserted : row.kind == 2 ? p.deleted : p.panel;
            context->FillRectangle(RectF(0, top, size.width, top + code_height), color(background));
            if (line == diff_focus)
                context->FillRectangle(RectF(0, top, 4, top + code_height), color(p.marker));
            if (row.kind == 3 || row.kind == 4) {
                text(row.text, 8 - scroll_x, top, row.kind == 3 ? p.ink : p.muted);
                continue;
            }
            text(row.number, 0, top, p.muted);
            text(row.sign, 44, top, p.ink);
            context->PushAxisAlignedClip(RectF(code_gutter, top, size.width, top + code_height), D2D1_ANTIALIAS_MODE_ALIASED);
            // Only inspect visible source rows. Leave the viewport at the double-click.
            if (!selected_word.empty()) {
                auto ident = [](wchar_t c) { return std::iswalnum(c) || c == L'_' || c == L'$'; };
                for (size_t at = 0; (at = row.value.find(selected_word, at)) != std::wstring::npos;
                     at += selected_word.size()) {
                    auto after = at + selected_word.size();
                    if ((at && ident(row.value[at - 1])) || (after < row.value.size() && ident(row.value[after]))) continue;
                    float left = code_gutter + position(row, static_cast<int>(at)) - scroll_x;
                    float right = code_gutter + position(row, static_cast<int>(after)) - scroll_x;
                    context->FillRectangle(RectF(left, top, right, top + code_height), color(p.focusedLine));
                    context->DrawLine(Point2F(left, top + code_height - 1), Point2F(right, top + code_height - 1), color(p.accent), 1);
                }
            }
            if (line == match_row) {
                const float left = code_gutter + position(row, match_first) - scroll_x;
                const float right = code_gutter + position(row, match_last) - scroll_x;
                context->FillRectangle(RectF(left, top, right, top + code_height), color(p.focusedLine));
                context->DrawLine(Point2F(left, top + code_height - 1), Point2F(right, top + code_height - 1), color(p.accent), 1);
            }
            if (line >= selection_start.row && line <= selection_end.row && selection_start.row >= 0) {
                const float left = code_gutter + (line == selection_start.row ? position(row, selection_start.column) : 0) - scroll_x;
                const float right = line == selection_end.row ? code_gutter + position(row, selection_end.column) - scroll_x : size.width;
                if (right > left) {
                    const auto selection = dark ? 0x385d87 : 0xc3ddf8;
                    context->FillRectangle(RectF(left, top, right, top + code_height), color(selection));
                }
            }
            text(row.text, code_gutter - scroll_x, top, p.ink);
            context->PopAxisAlignedClip();
        }
        context->PopAxisAlignedClip();
        paint_diff_scrollbars(bars, window_size);
    }

    bool draw() {
        if (!context && FAILED(setup())) return false;
        HRESULT resized = resize();
        if (resized == S_FALSE) return false;
        if (FAILED(resized)) {
            reset_device();
            if (FAILED(setup()) || resize() != S_OK) return false;
        }
        const auto size = viewport();
        context->BeginDraw();
        context->SetTransform(Matrix3x2F::Identity());
        if (diff_mode) {
            draw_diff(size);
            HRESULT hr = context->EndDraw();
            if (FAILED(hr)) {
                reset_device();
                InvalidateRect(window, nullptr, false);
                return false;
            }
            return true;
        }
        context->Clear(ColorF(palette().canvas));
        const UINT spacing = static_cast<UINT>(std::lround(std::max(8.0f, 16.0f * zoom) * dpi / 96.0f));
        if (tile(spacing)) {
            const auto grid_offset = [&](float offset) {
                return dip(std::round(std::fmod(offset * dpi / 96.0f, static_cast<float>(spacing))));
            };
            background->SetTransform(Matrix3x2F::Translation(grid_offset(offset_x), grid_offset(offset_y)));
            context->FillRectangle(RectF(0, 0, size.width, size.height), background.Get());
        }
        context->SetTransform(Matrix3x2F::Scale(zoom, zoom) * Matrix3x2F::Translation(offset_x, offset_y));
        const auto visible = RectF(-offset_x / zoom, -offset_y / zoom, (size.width - offset_x) / zoom, (size.height - offset_y) / zoom);
        for (const auto &edge : edges) {
            const auto &from = cards[by_id.at(edge.from)];
            const auto &to = cards[by_id.at(edge.to)];
            if (std::min(from.x, to.x) > visible.right || std::max(from.x, to.x) + design::cardWidth + 42 < visible.left ||
                std::min(from.y, to.y) > visible.bottom || std::max(from.y + from.height(), to.y + to.height()) < visible.top) continue;
            draw_edge(edge, from, to);
        }
        draw_shared_calls();
        draw_evidence_header();
        for (const auto &card : cards) {
            auto rect = card.bounds();
            if (rect.left > visible.right || rect.right < visible.left || rect.top > visible.bottom || rect.bottom < visible.top) continue;
            draw_card(card);
        }
        HRESULT hr = context->EndDraw();
        if (FAILED(hr)) {
            reset_device();
            InvalidateRect(window, nullptr, false);
            return false;
        }
        return true;
    }

    void present() {
        if (draw() && FAILED(swap->Present(1, 0))) {
            reset_device();
            InvalidateRect(window, nullptr, false);
        }
    }

    bool capture(LPCWSTR path) {
        if (!draw()) return false;
        ComPtr<ID3D11Texture2D> source, readback;
        HRESULT hr = swap->GetBuffer(0, IID_PPV_ARGS(&source));
        if (FAILED(hr)) return false;
        D3D11_TEXTURE2D_DESC desc{};
        source->GetDesc(&desc);
        desc.BindFlags = 0;
        desc.MiscFlags = 0;
        desc.Usage = D3D11_USAGE_STAGING;
        desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        if (FAILED(graphics->CreateTexture2D(&desc, nullptr, &readback))) return false;
        immediate->CopyResource(readback.Get(), source.Get());
        D3D11_MAPPED_SUBRESOURCE mapped{};
        if (FAILED(immediate->Map(readback.Get(), 0, D3D11_MAP_READ, 0, &mapped))) return false;
        HANDLE file = CreateFileW(path, GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        auto write = [file](const void *bytes, DWORD size) {
            DWORD written = 0;
            return WriteFile(file, bytes, size, &written, nullptr) && written == size;
        };
        bool success = false;
        if (file != INVALID_HANDLE_VALUE) {
            BITMAPINFOHEADER info{};
            info.biSize = sizeof(info);
            info.biWidth = static_cast<LONG>(desc.Width);
            info.biHeight = -static_cast<LONG>(desc.Height);
            info.biPlanes = 1;
            info.biBitCount = 32;
            info.biCompression = BI_RGB;
            BITMAPFILEHEADER header{};
            header.bfType = 0x4d42;
            header.bfOffBits = sizeof(header) + sizeof(info);
            header.bfSize = header.bfOffBits + desc.Width * 4 * desc.Height;
            success = write(&header, sizeof(header)) && write(&info, sizeof(info));
            for (UINT y = 0; success && y < desc.Height; ++y) {
                success = write(static_cast<const BYTE *>(mapped.pData) + y * mapped.RowPitch, desc.Width * 4);
            }
            CloseHandle(file);
        }
        immediate->Unmap(readback.Get(), 0);
        return success;
    }
};

Renderer *get(HWND window) {
    return reinterpret_cast<Renderer *>(GetPropW(window, L"CodeFlowMapRenderer"));
}

LRESULT CALLBACK paint(HWND window, UINT message, WPARAM wparam, LPARAM lparam, UINT_PTR, DWORD_PTR data) {
    auto renderer = reinterpret_cast<Renderer *>(data);
    switch (message) {
    case WM_ERASEBKGND:
        return 1;
    case WM_PAINT: {
        PAINTSTRUCT region;
        BeginPaint(window, &region);
        renderer->present();
        EndPaint(window, &region);
        return 0;
    }
    case WM_SIZE:
    case WM_DPICHANGED_AFTERPARENT:
        InvalidateRect(window, nullptr, false);
        break;
    case WM_NCDESTROY:
        RemoveWindowSubclass(window, paint, subclass_id);
        RemovePropW(window, L"CodeFlowMapRenderer");
        delete renderer;
        break;
    }
    return DefSubclassProc(window, message, wparam, lparam);
}

void redraw(HWND window) {
    InvalidateRect(window, nullptr, false);
}
} // namespace

BOOL cf_map_attach(HWND window) {
    auto renderer = std::make_unique<Renderer>(window);
    if (FAILED(renderer->setup())) return false;
    if (!SetWindowSubclass(window, paint, subclass_id, reinterpret_cast<DWORD_PTR>(renderer.get()))) return false;
    if (!SetPropW(window, L"CodeFlowMapRenderer", renderer.get())) {
        RemoveWindowSubclass(window, paint, subclass_id);
        return false;
    }
    renderer.release();
    redraw(window);
    return true;
}

void cf_map_begin(HWND window) {
    if (auto renderer = get(window)) {
        renderer->cards.clear();
        renderer->box_count = 0;
        renderer->edges.clear();
        renderer->return_routes.clear();
        renderer->incoming_calls.clear();
        renderer->by_id.clear();
        renderer->evidence_title = {};
    }
}

BOOL cf_map_add_card(HWND window, int id, float x, float y,
        LPCWSTR title, LPCWSTR path, LPCWSTR steps, int approved, int selected, int active) {
    auto renderer = get(window);
    if (!renderer || !title || !path || !steps || renderer->by_id.count(id)) return false;
    Card card{id, x, y,
        renderer->layout(title, renderer->title_format.Get(), design::cardWidth - 48, 24),
        renderer->layout(path, renderer->meta_format.Get(), design::cardWidth - 26, 18),
        {}, approved != 0, selected != 0, active, false, false, {}};
    std::wstring labels(steps);
    for (size_t start = 0; start < labels.size();) {
        auto end = labels.find(L'\n', start);
        card.steps.push_back(renderer->layout(labels.substr(start, end == std::wstring::npos ? end : end - start),
            renderer->body_format.Get(), design::cardWidth - 26, design::stepHeight, true));
        if (end == std::wstring::npos) break;
        start = end + 1;
    }
    renderer->by_id.emplace(id, renderer->cards.size());
    renderer->cards.push_back(std::move(card));
    ++renderer->box_count;
    return true;
}

void cf_map_annotate(HWND window, int id, int index, LPCWSTR text) {
    auto renderer = get(window);
    if (!renderer || !text || !*text || !renderer->by_id.count(id)) return;
    auto &card = renderer->cards[renderer->by_id.at(id)];
    auto label = renderer->layout(text, renderer->body_format.Get(), design::cardWidth - 26,
        design::stepHeight, true);
    if (index < 0) card.summary = std::move(label);
    else card.findings.emplace_back(index, std::move(label));
}

BOOL cf_map_add_evidence(HWND window, int id, LPCWSTR path, LPCWSTR preview, int approved) {
    auto renderer = get(window);
    if (!renderer || !path || !preview || renderer->by_id.count(id)) return false;
    Card card{id, 0, 0,
        renderer->layout(path, renderer->code_format.Get(), design::cardWidth - 64, 24),
        {}, {}, approved != 0, false, -1, true, false, {}};
    std::wstring code(preview);
    for (size_t start = 0; start < code.size();) {
        auto end = code.find(L'\n', start);
        card.signs.push_back(code[start]);
        card.steps.push_back(renderer->layout(code.substr(start, end == std::wstring::npos ? end : end - start),
            renderer->code_format.Get(), design::cardWidth - 24, 17));
        if (end == std::wstring::npos) break;
        start = end + 1;
    }
    renderer->by_id.emplace(id, renderer->cards.size());
    renderer->cards.push_back(std::move(card));
    ++renderer->box_count;
    return true;
}

BOOL cf_map_add_folder(HWND window, int id, LPCWSTR name, int heading) {
    auto renderer = get(window);
    if (!renderer || !name || renderer->by_id.count(id)) return false;
    Card card{id, 0, 0, renderer->layout(name, heading ? renderer->title_format.Get() : renderer->code_format.Get(),
        365, 26), {}, {}, false, false, -1, false, false, {}};
    card.folder = heading ? 2 : 1;
    DWRITE_TEXT_METRICS metrics{};
    if (card.title.text) card.title.text->GetMetrics(&metrics);
    card.folder_width = std::max(28.0f, metrics.width + 16);
    renderer->by_id.emplace(id, renderer->cards.size());
    renderer->cards.push_back(std::move(card));
    return true;
}

void cf_map_set_file_status(HWND window, int id, int status) {
    if (auto renderer = get(window); renderer && renderer->by_id.count(id))
        renderer->cards[renderer->by_id.at(id)].file_status = status;
}

void cf_map_reset_camera(HWND window, float zoom) {
    if (auto renderer = get(window)) {
        renderer->offset_x = renderer->offset_y = 0;
        renderer->zoom = zoom;
        redraw(window);
    }
}

void cf_map_select_evidence(HWND window, int id, int checked) {
    if (auto renderer = get(window); renderer && renderer->by_id.count(id))
        renderer->cards[renderer->by_id.at(id)].chosen = checked != 0;
}

void cf_map_evidence_header(HWND window, float x, float y, int count, int lines, int covered) {
    if (auto renderer = get(window)) {
        renderer->evidence_title = renderer->layout(L"Other changes in this flow", renderer->title_format.Get(), 235, 36);
        renderer->evidence_summary = renderer->layout(std::to_wstring(lines) + L" changed lines shown here · " +
            std::to_wstring(covered) + L" covered by flow cards", renderer->meta_format.Get(), 440, 16);
        renderer->evidence_action = renderer->layout(L"Approve selected (" + std::to_wstring(count) + L")", renderer->body_format.Get(), 130, 35);
        renderer->evidence_x = x;
        renderer->evidence_y = y;
        renderer->evidence_count = count;
    }
}

float cf_map_height(HWND window, int id) {
    auto renderer = get(window);
    return renderer && renderer->by_id.count(id)
        ? renderer->cards[renderer->by_id.at(id)].height() : 0;
}

void cf_map_place(HWND window, int id, float x, float y) {
    if (auto renderer = get(window); renderer && renderer->by_id.count(id)) {
        auto &card = renderer->cards[renderer->by_id.at(id)];
        card.x = x;
        card.y = y;
    }
}

void cf_map_approve(HWND window, int id, int value) {
    if (auto renderer = get(window); renderer && renderer->by_id.count(id)) {
        renderer->cards[renderer->by_id.at(id)].approved = value != 0;
    }
}

float cf_map_space_columns(HWND window) {
    auto renderer = get(window);
    if (!renderer) return 0;
    // A shared call is one labelled destination, with a branch for each source.
    // Restrict it to a single caption and the space above a lower row.
    for (const auto &[id, indices] : renderer->incoming_calls) {
        if (indices.size() < 2) continue;
        const auto &target = renderer->cards[renderer->by_id.at(id)];
        const auto &first = renderer->edges[indices.front()];
        bool lower = false, compatible = true;
        for (auto index : indices) {
            const auto &edge = renderer->edges[index];
            const auto &source = renderer->cards[renderer->by_id.at(edge.from)];
            lower |= source.y < target.y;
            compatible &= edge.label == first.label && edge.from != id && source.y <= target.y;
        }
        for (auto index : indices) renderer->edges[index].shared_call = lower && compatible;
    }
    // Keep unlabelled columns compact. Expand only the gutters that actually
    // contain captions, before focus, camera fitting, rendering and hit tests.
    struct Column { float required = 0, shift = 0; };
    std::map<float, Column> columns;
    for (const auto &card : renderer->cards) columns.try_emplace(card.x);
    for (const auto &edge : renderer->edges) {
        if (edge.shared_call || !edge.caption.text) continue;
        const auto &from = renderer->cards[renderer->by_id.at(edge.from)];
        const auto &to = renderer->cards[renderer->by_id.at(edge.to)];
        const bool side = edge.kind >= 2 && std::abs(from.y - to.y) < 70;
        if (!side && from.y < to.y) continue;
        DWRITE_TEXT_METRICS metrics{};
        if (FAILED(edge.caption.text->GetMetrics(&metrics)) || metrics.width <= 0) continue;
        const float width = std::min(metrics.width, edge.caption.text->GetMaxWidth());
        const float inset = side ? 8.f : edge.caption_inset();
        auto &column = columns[side ? std::min(from.x, to.x) : to.x];
        column.required = std::max(column.required, design::cardWidth + inset + std::ceil(width) + 12.f);
    }
    float shift = 0, next = 0;
    for (auto &[x, column] : columns) {
        shift = std::max(shift, next - x);
        column.shift = shift;
        next = x + shift + column.required;
    }
    float evidence_shift = 0;
    for (auto &card : renderer->cards) {
        const float amount = columns.at(card.x).shift;
        if (card.evidence) evidence_shift = amount;
        card.x += amount;
    }
    return evidence_shift;
}

void cf_map_connect(HWND window, int from, int to) {
    if (auto renderer = get(window); renderer && renderer->by_id.count(from) && renderer->by_id.count(to)) {
        renderer->edges.push_back({from, to, 0, -1, {}});
    }
}
void cf_map_route(HWND window, int from, int to, int kind, int anchor, LPCWSTR caption) {
    if (auto renderer = get(window); renderer && renderer->by_id.count(from) && renderer->by_id.count(to)) {
        renderer->edges.push_back({from, to, kind, anchor,
            renderer->layout(caption ? caption : L"", renderer->meta_format.Get(), 230, 18), caption ? caption : L""});
        if (kind == 0 && anchor >= 0 && caption && *caption)
            renderer->incoming_calls[to].push_back(renderer->edges.size() - 1);
        // Allocate once while building the scene. The farthest child uses the
        // outer rail and returns above nearer children, avoiding crossings.
        const auto top = [&](int id) { return renderer->cards[renderer->by_id.at(id)].y; };
        if ((kind == 1 || kind == 3) && top(from) >= top(to) + (kind == 3 ? 70 : 0)) {
            auto &routes = renderer->return_routes[to];
            auto pos = std::upper_bound(routes.begin(), routes.end(), top(from),
                [&](float y, size_t i) { return y < top(renderer->edges[i].from); });
            routes.insert(pos, renderer->edges.size() - 1);
            for (size_t i = 0; i < routes.size(); ++i) {
                auto &edge = renderer->edges[routes[i]];
                edge.return_lane = static_cast<int>(i);
                edge.return_count = static_cast<int>(routes.size());
            }
        }
    }
}

void cf_map_connection_detail(HWND window, int full) {
    if (auto renderer = get(window)) {
        renderer->full_connections = full != 0;
        redraw(window);
    }
}
void cf_map_commit(HWND window) { redraw(window); }

void cf_map_pan(HWND window, float dx, float dy) {
    if (auto renderer = get(window)) {
        renderer->offset_x += renderer->dip(dx);
        renderer->offset_y += renderer->dip(dy);
        redraw(window);
    }
}

void cf_map_zoom(HWND window, float x, float y, float amount) {
    if (auto renderer = get(window)) {
        float next = std::clamp(renderer->zoom * amount, 0.25f, 2.5f);
        float ratio = next / renderer->zoom;
        x = renderer->dip(x);
        y = renderer->dip(y);
        renderer->offset_x = x - (x - renderer->offset_x) * ratio;
        renderer->offset_y = y - (y - renderer->offset_y) * ratio;
        renderer->zoom = next;
        redraw(window);
    }
}

int cf_map_zoom_percent(HWND window) {
    auto renderer = get(window);
    return renderer ? static_cast<int>(std::lround(100 * renderer->zoom)) : 100;
}

void cf_map_fit(HWND window) {
    auto renderer = get(window);
    if (!renderer || renderer->cards.empty()) return;
    auto bounds = renderer->cards.front().bounds();
    for (const auto &card : renderer->cards) {
        auto rect = card.bounds();
        bounds = RectF(std::min(bounds.left, rect.left), std::min(bounds.top, rect.top),
            std::max(bounds.right, rect.right), std::max(bounds.bottom, rect.bottom));
    }
    const auto viewport = renderer->viewport();
    renderer->zoom = std::clamp(std::min((viewport.width - 40) / (bounds.right - bounds.left),
        (viewport.height - 40) / (bounds.bottom - bounds.top)), 0.25f, 1.0f);
    renderer->offset_x = 20 - bounds.left * renderer->zoom;
    renderer->offset_y = 20 - bounds.top * renderer->zoom;
    redraw(window);
}

void cf_map_center(HWND window, int id) {
    if (auto renderer = get(window); renderer && renderer->by_id.count(id)) {
        const auto &selected = renderer->cards[renderer->by_id.at(id)];
        const auto card = selected.bounds();
        const auto screen = renderer->viewport();
        const auto left = card.left * renderer->zoom + renderer->offset_x;
        const float width = selected.width() * renderer->zoom;
        if (left < 2 || width >= screen.width - 16)
            renderer->offset_x = 8 - card.left * renderer->zoom;
        else if (left + width > screen.width - 8)
            renderer->offset_x = screen.width - 8 - card.right * renderer->zoom;
        float start = card.top;
        float end = card.bottom;
        if (!selected.evidence && selected.active > 0 && selected.active < static_cast<int>(selected.steps.size())
                && selected.height() * renderer->zoom > screen.height - 24) {
            start += design::cardHeader + selected.summary.height;
            for (int i = 0; i < selected.active; ++i) start += selected.steps[i].height;
            end = start + selected.steps[selected.active].height;
        }
        if (start * renderer->zoom + renderer->offset_y < 12 || (end - start) * renderer->zoom > screen.height - 24)
            renderer->offset_y = 12 - start * renderer->zoom;
        else if (end * renderer->zoom + renderer->offset_y > screen.height - 12)
            renderer->offset_y = screen.height - 12 - end * renderer->zoom;
        redraw(window);
    }
}

void cf_map_focus(HWND window, int id, int step) {
    if (auto renderer = get(window)) {
        for (auto &card : renderer->cards) {
            card.selected = card.id == id;
            card.active = card.selected ? step : -1;
        }
        redraw(window);
    }
}

void cf_map_theme(HWND window, BOOL dark) {
    if (auto renderer = get(window); renderer && renderer->dark != (dark != 0)) {
        renderer->dark = dark != 0;
        renderer->background.Reset();
        renderer->repaint_tokens();
        redraw(window);
    }
}

MapHit cf_map_hit(HWND window, float x, float y) {
    if (auto renderer = get(window)) {
        x = (renderer->dip(x) - renderer->offset_x) / renderer->zoom;
        y = (renderer->dip(y) - renderer->offset_y) / renderer->zoom;
        if (renderer->show_evidence_header() && renderer->evidence_count &&
            contains(RectF(renderer->evidence_x + 235, renderer->evidence_y, renderer->evidence_x + 386, renderer->evidence_y + 36), x, y))
            return {-2, -1, 0};
        for (auto card = renderer->cards.rbegin(); card != renderer->cards.rend(); ++card) {
            if (!contains(card->bounds(), x, y)) continue;
            if (card->folder) continue;
            float dx = x - card->x, dy = y - card->y;
            if (card->evidence) {
                if (!card->file_status && contains(RectF(1, 2, 29, 33), dx, dy)) return {card->id, -1, 2};
                if (contains(RectF(design::cardWidth - 31, 2, design::cardWidth, 34), dx, dy))
                    return {card->id, -1, 1};
                return {card->id, -1, 0};
            }
            float check_x = design::cardWidth - 1 - design::cardInset - 16;
            if (contains(RectF(check_x - 5, 8, check_x + 21, 35), dx, dy)) return {card->id, -1, 1};
            if (renderer->detail_opacity(*card) <= 0.0f) return {card->id, -1, 0};
            float top = design::cardHeader + card->summary.height;
            for (size_t step = 0; step < card->steps.size(); ++step) {
                if (dy >= top && dy < top + card->steps[step].height) {
                    return {card->id, static_cast<int>(step), 0};
                }
                top += card->steps[step].height;
            }
            for (const auto &finding : card->findings) {
                if (dy >= top && dy < top + finding.second.height) return {card->id, finding.first, 3};
                top += finding.second.height;
            }
            return {card->id, -1, 0};
        }
    }
    return {-1, -1, 0};
}

void cf_diff_begin(HWND window) {
    if (auto renderer = get(window)) {
        renderer->diff_mode = true;
        renderer->selected_word.clear();
        renderer->code_rows.clear();
        renderer->widest_code_row = 0;
        renderer->scroll_y = renderer->scroll_x = 0;
        renderer->diff_focus = -1;
        renderer->match_row = -1;
        renderer->selection_start = renderer->selection_end = {-1, 0};
    }
}

void cf_diff_row(HWND window, LPCWSTR number, LPCWSTR sign, LPCWSTR text, int kind) {
    if (auto renderer = get(window)) {
        DiffRow row{number, sign, text, {}, {}, {}, kind, {}};
        // Estimate the scroll limit from fixed-width text without laying out
        // thousands of offscreen lines. Tabs use their default four-cell width.
        auto cells = row.value.size() + 3 * std::count(row.value.begin(), row.value.end(), L'\t');
        renderer->widest_code_row = std::max(renderer->widest_code_row, cells);
        renderer->code_rows.push_back(std::move(row));
    }
}

void cf_diff_token(HWND window, int row, int first, int last, int kind) {
    if (auto renderer = get(window); renderer && row >= 0 && row < static_cast<int>(renderer->code_rows.size()) && first >= 0 && last > first) {
        auto &line = renderer->code_rows[row];
        line.tokens.push_back({{static_cast<UINT32>(first), static_cast<UINT32>(last - first)}, kind});
        if (line.text.text) renderer->paint_token(line, line.tokens.back());
    }
}

void cf_diff_set_font_size(HWND window, int pixels) {
    if (auto renderer = get(window)) {
        renderer->update_code_size(static_cast<float>(pixels));
        redraw(window);
    }
}

void cf_diff_focus(HWND window, int row) {
    if (auto renderer = get(window)) {
        if (renderer->diff_focus == row) return;
        renderer->diff_focus = row;
        const float code_height = renderer->code_height();
        float y = row * code_height;
        float height = renderer->diff_scrollbars(renderer->viewport()).content_view.height;
        if (row >= 0 && (y < renderer->scroll_y + code_height || y > renderer->scroll_y + height * 0.8f)) {
            renderer->scroll_y = y - height * 0.25f;
            renderer->clamp_diff();
        }
        redraw(window);
    }
}

void cf_diff_scroll(HWND window, float dx, float dy) {
    if (auto renderer = get(window)) {
        renderer->scroll_x += dx;
        renderer->scroll_y += dy;
        renderer->clamp_diff();
        redraw(window);
    }
}

void cf_diff_match(HWND window, int row, int first, int last) {
    auto renderer = get(window);
    if (!renderer) return;
    renderer->match_row = row;
    renderer->match_first = first;
    renderer->match_last = last;
    if (row >= 0 && row < static_cast<int>(renderer->code_rows.size())) {
        const auto view = renderer->diff_scrollbars(renderer->viewport()).content_view;
        const float code_height = renderer->code_height();
        const float y = row * code_height;
        if (y < renderer->scroll_y || y + code_height > renderer->scroll_y + view.height)
            renderer->scroll_y = y - view.height * .25f;
        auto &line = renderer->code_rows[row];
        renderer->prepare_row(line);
        float x = renderer->position(line, first);
        if (x < renderer->scroll_x || x + code_gutter + 24 > renderer->scroll_x + view.width)
            renderer->scroll_x = std::max(0.0f, x - 12);
        renderer->clamp_diff();
    }
    redraw(window);
}

int cf_diff_scrollbar_at(HWND window, float x, float y) {
    auto renderer = get(window);
    if (!renderer) return 0;
    const auto viewport = renderer->viewport();
    const auto bars = renderer->diff_scrollbars(viewport);
    x = renderer->dip(x);
    y = renderer->dip(y);
    if (bars.max_y > 0 && contains(RectF(bars.content_view.width, 0, viewport.width,
            bars.content_view.height), x, y)) return 1;
    if (bars.max_x > 0 && contains(RectF(0, bars.content_view.height, bars.content_view.width,
            viewport.height), x, y)) return 2;
    return 0;
}

void cf_diff_drag_scrollbar(HWND window, int axis, float coordinate, BOOL begin) {
    if (auto renderer = get(window); renderer && (axis == 1 || axis == 2) &&
            renderer->move_diff_scrollbar(axis == 1, renderer->dip(coordinate), begin))
        redraw(window);
}

TextHit cf_diff_hit(HWND window, float x, float y) {
    auto renderer = get(window);
    if (!renderer || renderer->code_rows.empty()) return {-1, 0};
    auto index = static_cast<int>((renderer->dip(y) + renderer->scroll_y - code_top) / renderer->code_height());
    index = std::clamp(index, 0, static_cast<int>(renderer->code_rows.size()) - 1);
    auto &row = renderer->code_rows[index];
    renderer->prepare_row(row);
    auto layout = row.text.text;
    BOOL trailing = false, inside = false;
    DWRITE_HIT_TEST_METRICS hit{};
    const float gutter = row.kind == 3 || row.kind == 4 ? 8 : code_gutter;
    if (!layout || FAILED(layout->HitTestPoint(renderer->dip(x) + renderer->scroll_x - gutter, renderer->code_height() * .5f,
            &trailing, &inside, &hit))) return {index, 0};
    return {index, static_cast<int>(hit.textPosition + (trailing ? hit.length : 0))};
}

void cf_diff_word(HWND window, LPCWSTR word) {
    if (auto renderer = get(window)) {
        renderer->selected_word = word;
        redraw(window);
    }
}

void cf_diff_select(HWND window, int first_row, int first_column, int last_row, int last_column) {
    if (auto renderer = get(window)) {
        renderer->selected_word.clear();
        renderer->selection_start = {first_row, first_column};
        renderer->selection_end = {last_row, last_column};
        redraw(window);
    }
}

BOOL cf_map_capture(HWND window, LPCWSTR path) {
    auto renderer = get(window);
    return renderer && renderer->capture(path);
}
HRESULT cf_map_device(HWND window) {
    auto renderer = get(window);
    return renderer ? renderer->hardware : E_HANDLE;
}
