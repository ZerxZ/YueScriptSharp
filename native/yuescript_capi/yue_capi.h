#ifndef YUESCRIPT_CAPI_H
#define YUESCRIPT_CAPI_H

#include <stdint.h>

#if defined(_WIN32) || defined(__CYGWIN__)
    #if defined(YUE_CAPI_EXPORTS)
        #define YUE_CAPI_API __declspec(dllexport)
    #else
        #define YUE_CAPI_API __declspec(dllimport)
    #endif
#elif defined(__GNUC__) && __GNUC__ >= 4
    #define YUE_CAPI_API __attribute__((visibility("default")))
#else
    #define YUE_CAPI_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

/**
 * Compilation options passed from managed code to the YueScript compiler core.
 * All boolean flags use 0 (false) / non-zero (true) for stable C ABI layout.
 */
typedef struct YueCompileOptionsC {
    /** Target Lua version string (e.g. "5.1", "5.2", "5.3", "5.4", "5.5"), or NULL for default. */
    const char* target_lua_version;
    /** Emit trailing `-- <line>` comments to map generated Lua lines back to `.yue` source lines. */
    int32_t reserve_line_number;
    /** Implicitly return the last expression of the root chunk. */
    int32_t implicit_return_root;
    /** Enable global variable linting during compilation. */
    int32_t lint_global;
    /** Enable YueScript compile-time macro expansion. */
    int32_t use_macro;
} YueCompileOptionsC;

/**
 * Result returned by yue_compile.
 * Callers MUST release heap-allocated strings by calling yue_free_result(&result).
 */
typedef struct YueCompileResultC {
    /** 1 on success, 0 on compilation failure. */
    int32_t success;
    /** UTF-8 encoded Lua source code on success, or NULL on failure. */
    char* lua_code;
    /** UTF-8 encoded error diagnostic on failure, or NULL on success. */
    char* error_msg;
    /** 1-based line number of the syntax/compile error, or 0 if unavailable. */
    int32_t error_line;
    /** 1-based column number of the syntax/compile error, or 0 if unavailable. */
    int32_t error_col;
} YueCompileResultC;

/**
 * Compiles UTF-8 YueScript source code into standard Lua source code.
 * Does NOT link or invoke any Lua VM runtime.
 */
YUE_CAPI_API YueCompileResultC yue_compile(const char* source_utf8, const YueCompileOptionsC* options);

/**
 * Releases memory owned by a YueCompileResultC returned by yue_compile.
 * Safe to call multiple times or with NULL.
 */
YUE_CAPI_API void yue_free_result(YueCompileResultC* result);

/**
 * Returns a statically allocated UTF-8 string containing the YueScript compiler version.
 * Do NOT free the returned pointer.
 */
YUE_CAPI_API const char* yue_version(void);

#ifdef __cplusplus
}
#endif

#endif /* YUESCRIPT_CAPI_H */
