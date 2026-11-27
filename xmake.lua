set_project("yuescript_capi")
set_version("0.1.0")
set_xmakever("2.8.0")

add_rules("mode.debug", "mode.release")

option("yuescript_dir")
    set_default("auto")
    set_showmenu(true)
    set_description("Path to cloned IppClub/YueScript repository ('auto' checks native/third_party/YueScript then .external/YueScript)")
option_end()

local function resolve_yuescript_dir()
    local configured = get_config("yuescript_dir")
    if configured and configured ~= "" and configured ~= "auto" then
        if os.isfile(path.join(configured, "src", "yuescript", "yue_compiler.h")) then
            return configured
        end
        return nil
    end

    local candidates = {
        "native/third_party/YueScript",
        ".external/YueScript"
    }
    for _, dir in ipairs(candidates) do
        if os.isfile(path.join(dir, "src", "yuescript", "yue_compiler.h")) then
            return dir
        end
    end
    return nil
end

target("yuescript_capi")
    set_kind("shared")
    set_languages("cxx20")
    set_symbols("hidden")

    add_defines("YUE_CAPI_EXPORTS")
    add_includedirs("native/yuescript_capi", { public = true })
    add_files("native/yuescript_capi/yue_capi.cpp")

    if is_plat("windows") then
        add_cxflags("/utf-8", "/Zc:__cplusplus", { tools = { "cl" } })
        -- Statically link MSVC CRT in release so yuescript_capi.dll has zero external VC++ redistributable dependency.
        if is_mode("release") then
            set_runtimes("MT")
        else
            set_runtimes("MTd")
        end
    elseif is_plat("macosx") then
        add_cxflags("-fvisibility=hidden", "-fPIC")
        add_shflags("-install_name", "@rpath/libyuescript_capi.dylib", { force = true })
    else
        add_cxflags("-fvisibility=hidden", "-fPIC")
    end

    on_load(function (target)
        local yue_dir = resolve_yuescript_dir()
        if yue_dir then
            target:add("defines", "YUESCRIPT_HAS_UPSTREAM", "YUE_COMPILER_ONLY", "YUE_NO_MACRO", "YUE_UTF8_IMPL")
            target:add("includedirs", path.join(yue_dir, "src"), path.join(yue_dir, "src", "3rdParty"))
            -- Compile ONLY the YueScript parser/AST/compiler core (deliberately excluding
            -- yuescript.cpp / Lua C API bindings so ZERO Lua VM symbols are linked).
            local core_sources = {
                "ast.cpp",
                "parser.cpp",
                "yue_ast.cpp",
                "yue_parser.cpp",
                "yue_compiler.cpp"
            }
            for _, src in ipairs(core_sources) do
                local full = path.join(yue_dir, "src", "yuescript", src)
                if os.isfile(full) then
                    target:add("files", full)
                end
            end
        else
            print("Note: Upstream IppClub/YueScript not found. Building stub library.")
        end
    end)

    after_build(function (target)
        -- Stage the built shared library into runtimes/<rid>/native/
        local plat = target:plat()
        local os_part = (plat == "windows") and "win"
            or (plat == "macosx") and "osx"
            or "linux"
        local arch = target:arch() or "x64"
        local arch_part = (arch == "x86_64" or arch == "x64") and "x64"
            or (arch == "arm64" or arch == "aarch64") and "arm64"
            or (arch == "x86" or arch == "i386") and "x86"
            or arch
        local rid = os_part .. "-" .. arch_part
        local dest_dir = path.join(os.projectdir(), "runtimes", rid, "native")
        os.mkdir(dest_dir)
        os.cp(target:targetfile(), dest_dir)
        print("Staged native binary to " .. path.join(dest_dir, path.filename(target:targetfile())))
    end)
target_end()
