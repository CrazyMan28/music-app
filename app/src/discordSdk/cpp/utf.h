// UTF-16 <-> UTF-8 for the JNI bridge. JNI's own *UTF* functions use Java's "modified UTF-8", which
// encodes emoji as surrogate pairs: not valid UTF-8 for Discord's SDK, and rejected by CheckJNI in the
// other direction. Invalid input becomes U+FFFD instead of failing.
#pragma once

#include <cstddef>
#include <cstdint>
#include <string>

namespace musicapp {

inline void AppendUtf8(std::string& out, uint32_t c) {
    if (c < 0x80) {
        out += static_cast<char>(c);
    } else if (c < 0x800) {
        out += static_cast<char>(0xC0 | (c >> 6));
        out += static_cast<char>(0x80 | (c & 0x3F));
    } else if (c < 0x10000) {
        out += static_cast<char>(0xE0 | (c >> 12));
        out += static_cast<char>(0x80 | ((c >> 6) & 0x3F));
        out += static_cast<char>(0x80 | (c & 0x3F));
    } else {
        out += static_cast<char>(0xF0 | (c >> 18));
        out += static_cast<char>(0x80 | ((c >> 12) & 0x3F));
        out += static_cast<char>(0x80 | ((c >> 6) & 0x3F));
        out += static_cast<char>(0x80 | (c & 0x3F));
    }
}

inline std::string Utf16ToUtf8(const char16_t* chars, size_t length) {
    std::string out;
    out.reserve(length);
    for (size_t i = 0; i < length; ++i) {
        uint32_t c = chars[i];
        if (c >= 0xD800 && c <= 0xDBFF && i + 1 < length && chars[i + 1] >= 0xDC00 && chars[i + 1] <= 0xDFFF) {
            c = 0x10000 + ((c - 0xD800) << 10) + (static_cast<uint32_t>(chars[i + 1]) - 0xDC00);
            ++i;
        } else if (c >= 0xD800 && c <= 0xDFFF) {
            c = 0xFFFD;  // a lone surrogate
        }
        AppendUtf8(out, c);
    }
    return out;
}

inline std::u16string Utf8ToUtf16(const std::string& text) {
    std::u16string out;
    out.reserve(text.size());
    const auto* bytes = reinterpret_cast<const unsigned char*>(text.data());
    const size_t size = text.size();
    size_t i = 0;
    while (i < size) {
        uint32_t c = bytes[i];
        size_t extra;
        uint32_t min;
        if (c < 0x80) { extra = 0; min = 0; }
        else if (c >= 0xC2 && c <= 0xDF) { c &= 0x1F; extra = 1; min = 0x80; }
        else if (c >= 0xE0 && c <= 0xEF) { c &= 0x0F; extra = 2; min = 0x800; }
        else if (c >= 0xF0 && c <= 0xF4) { c &= 0x07; extra = 3; min = 0x10000; }
        else { out += u'\uFFFD'; ++i; continue; }
        bool valid = i + extra < size;
        for (size_t k = 1; valid && k <= extra; ++k) {
            if ((bytes[i + k] & 0xC0) != 0x80) valid = false;
            else c = (c << 6) | (bytes[i + k] & 0x3F);
        }
        if (!valid || c < min || c > 0x10FFFF || (c >= 0xD800 && c <= 0xDFFF)) {
            out += u'\uFFFD';
            ++i;
            continue;
        }
        i += extra + 1;
        if (c >= 0x10000) {
            c -= 0x10000;
            out += static_cast<char16_t>(0xD800 + (c >> 10));
            out += static_cast<char16_t>(0xDC00 + (c & 0x3FF));
        } else {
            out += static_cast<char16_t>(c);
        }
    }
    return out;
}

}  // namespace musicapp
