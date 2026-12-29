#!/usr/bin/env python3
"""Build the TransRoad converted player host from the pinned player."""

import argparse
import os
from pathlib import Path
import runpy

PORT = Path(__file__).resolve().parent
REPO = Path(os.environ["PCNATIVE_ROOT"]).resolve(strict=True)


def fleet_runtime(overrides, replace_once):
    # Keep direct external transfers and stack-cleaning returns on the
    # interpreter path. Only link direct calls between generated Mono blocks.
    transfer = (REPO / "runtime/jit_x86.c").read_text()
    transfer = replace_once(
        transfer, "category == ZYDIS_CATEGORY_CALL || category == ZYDIS_CATEGORY_RET ||",
        """(category == ZYDIS_CATEGORY_CALL &&
                 j->op[0].type == ZYDIS_OPERAND_TYPE_IMMEDIATE &&
                 !rt_interp_is_exec(p + j->in.length + (u64)j->op[0].imm.value.s)) ||
                (category == ZYDIS_CATEGORY_RET && j->in.operand_count_visible != 0) ||""",
    )
    at = "        a64_ldst_simm(A, 3, 1, 0, rsp, 8, 1);"
    transfer = replace_once(transfer, at, """        if (jc->interpreter_control) {
            // Mono can unwind into a different generated frame at a host boundary.
            // Keep the entire RET in the interpreter in that case, before popping.
            a64_ldr(A, 1, T3, XSP, FR_ENTRY_RSP);
            a64_cmp(A, 1, rsp, T3);
            u32 *local = a64_here(A);
            a64_put(A, 0x54000000u | C_LO);
            a64_mov_imm(A, 0, j->pc);
            a64_movz(A, 1, 1, 0, 0);
            a64_movz(A, 1, 2, EXIT_INTERP, 0);
            a64_b(A, rt_jit_stubs.exit);
            a64_patch_cbz(local, a64_here(A));
        }
""" + at)
    # Spill at the dispatch boundary before calling back into the native
    # player. The return address has already been pushed by x_branch.
    call = """        emit_fast_lookup(jc);
        a64_mov(A, 1, 1, 0);
        a64_ldr(A, 1, 0, XSP, FR_JS);
        jit_emit_call_c(jc, (void *)rt_jit_h_call);"""
    transfer = replace_once(transfer, call, """        emit_fast_lookup(jc);
        if (jc->interpreter_control) {
            a64_mov_imm(A, 1, NEXT(j));
            a64_movz(A, 1, 2, EXIT_CALL, 0);
            a64_b(A, rt_jit_stubs.exit);
            return 1;
        }
""" + call.split("\n", 1)[1])
    transfer = replace_once(
        transfer, "        if (ends_trace(j)) break;",
        "        if (ends_trace(j) || (jc->interpreter_control && j->in.meta.category == ZYDIS_CATEGORY_CALL)) break;",
    )
    cache = (REPO / "runtime/jit.c").read_text()
    cache = replace_once(cache, "#define NOJIT_N 4096", "#define NOJIT_N 65536")
    key = "nojit[(pc * 0x9E3779B97F4A7C15ull) >> 52]"
    if cache.count(key) != 2:
        raise ValueError("Unexpected JIT rejection table")
    cache = cache.replace(key, key.replace("52]", "48]"))
    cache = replace_once(cache, "#define HOT_N 16384", "#define HOT_N 131072")
    index = "u32 i = (u32)((pc * 0x9E3779B97F4A7C15ull) >> 50);"
    cache = replace_once(cache, index, index.replace("50);", "47);"))
    before = "        JBlock *nb = lookup_or_compile(t);"
    cache = replace_once(cache, before, """        if (interpreter_control && r == EXIT_CALL && !rt_interp_is_exec(t)) {
            if (rt_try_native(c, t)) {
                t = js.exit_aux;
                r = EXIT_RET;
            }
        }
""" + before)
    # Keep cache masks consistent in the C lookup and generated ARM code.
    source, flags = overrides["interp"]
    source = replace_once(source, "#define EXEC_CACHE_SIZE 256", "#define EXEC_CACHE_SIZE 4096")
    overrides["interp"] = (source, flags)
    transfer = replace_once(transfer, "a64_log_imm(A, 1, 0, T4, T4, 0xFFFF);", "a64_log_imm(A, 1, 0, T4, T4, 0x3FFFF);")
    cache = replace_once(cache, "#define FAST_BITS 16", "#define FAST_BITS 18")
    overrides["jit_x86"] = (transfer, flags)
    overrides["jit"] = (cache, flags)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("generated", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--deps", type=Path, default=os.environ.get("PCNATIVE_DEPS_ROOT"),
                        required="PCNATIVE_DEPS_ROOT" not in os.environ)
    parser.add_argument("-j", type=int, default=4)
    args = parser.parse_args()
    base = runpy.run_path(str(REPO / "ports/captain-of-industry/build_host.py"))
    base["link"](args.generated.resolve(strict=True), args.output.resolve(),
                 args.deps.resolve(strict=True), args.j, customize_runtime=fleet_runtime)


if __name__ == "__main__":
    main()
