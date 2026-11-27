#include "yue_capi.h"

#include <cstdlib>
#include <cstring>
#include <exception>
#include <string>

#if defined(YUESCRIPT_HAS_UPSTREAM)
// Official IppClub/YueScript compiler core header (YUE_COMPILER_ONLY + YUE_NO_MACRO: ZERO Lua VM linked).
#include "yuescript/yue_compiler.h"
#endif

namespace {

char* dup_utf8(const std::string& text) {
    const std::size_t size = text.size();
    char* buffer = static_cast<char*>(std::malloc(size + 1));
    if (!buffer) {
        return nullptr;
    }
    if (size > 0) {
        std::memcpy(buffer, text.data(), size);
    }
    buffer[size] = '\0';
    return buffer;
}

YueCompileResultC make_error(const std::string& message, int32_t line = 0, int32_t col = 0) {
    YueCompileResultC result{};
    result.success = 0;
    result.lua_code = nullptr;
    result.error_msg = dup_utf8(message);
    result.error_line = line;
    result.error_col = col;
    return result;
}

YueCompileResultC make_success(const std::string& lua_code) {
    YueCompileResultC result{};
    result.success = 1;
    result.lua_code = dup_utf8(lua_code);
    result.error_msg = nullptr;
    result.error_line = 0;
    result.error_col = 0;
    return result;
}

} // namespace

extern "C" {

YUE_CAPI_API YueCompileResultC yue_compile(const char* source_utf8, const YueCompileOptionsC* options) {
    if (!source_utf8) {
        return make_error("Input source_utf8 pointer is null.", 0, 0);
    }

    const YueCompileOptionsC default_opts{
        /* target_lua_version   */ "5.4",
        /* reserve_line_number  */ 1,
        /* implicit_return_root */ 1,
        /* lint_global          */ 0,
        /* use_macro            */ 0
    };
    const YueCompileOptionsC& opts = options ? *options : default_opts;

    try {
#if defined(YUESCRIPT_HAS_UPSTREAM)
        yue::YueConfig config{};
        config.reserveLineNumber = opts.reserve_line_number != 0;
        config.implicitReturnRoot = opts.implicit_return_root != 0;
        config.lintGlobalVariable = opts.lint_global != 0;
        config.useSpaceOverTab = false;
        if (opts.target_lua_version && opts.target_lua_version[0] != '\0') {
            config.options["target"] = opts.target_lua_version;
        }
        // Compiler-only build intentionally disables Lua-backed macro execution (YUE_NO_MACRO)
        // so yuescript_capi never links any Lua VM symbols.
        (void)opts.use_macro;

        yue::YueCompiler compiler{};
        yue::CompileInfo info = compiler.compile(std::string_view(source_utf8), config);
        if (info.error) {
            const std::string& msg = !info.error->displayMessage.empty()
                ? info.error->displayMessage
                : info.error->msg;
            return make_error(
                msg,
                static_cast<int32_t>(info.error->line),
                static_cast<int32_t>(info.error->col)
            );
        }
        return make_success(info.codes);
#else
        (void)opts;
        return make_error(
            "yuescript_capi was built without upstream IppClub/YueScript sources. "
            "Clone https://github.com/IppClub/YueScript into native/third_party/YueScript "
            "(or .external/YueScript) and rebuild with `xmake`.",
            0,
            0
        );
#endif
    } catch (const std::exception& ex) {
        return make_error(std::string("Unhandled C++ exception in yue_compile: ") + ex.what(), 0, 0);
    } catch (...) {
        return make_error("Unhandled unknown C++ exception in yue_compile.", 0, 0);
    }
}

YUE_CAPI_API void yue_free_result(YueCompileResultC* result) {
    if (!result) {
        return;
    }
    if (result->lua_code) {
        std::free(result->lua_code);
        result->lua_code = nullptr;
    }
    if (result->error_msg) {
        std::free(result->error_msg);
        result->error_msg = nullptr;
    }
    result->success = 0;
    result->error_line = 0;
    result->error_col = 0;
}

YUE_CAPI_API const char* yue_version(void) {
#if defined(YUESCRIPT_HAS_UPSTREAM)
    static const std::string version_str(yue::version);
    return version_str.c_str();
#else
    return "0.0.0-stub";
#endif
}

} // extern "C"
