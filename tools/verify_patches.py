"""校验所有 HarmonyPatch 目标在游戏 Assembly-CSharp 里真实存在。

背景：HarmonyPatch 指向不存在的方法（例如给没有 Awake 的 BuildManager 写 Awake 补丁），
Harmony.PatchAll 会抛异常，导致**整个模组加载失败、所有功能失效**，但编译期不报错。
编译能过 ≠ 能加载，这里用元数据直接读游戏程序集做权威校验。
"""
import io, os, re, sys, glob

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# 默认用 1.7 的反编译源码；可用环境变量 SFS_SRC 指向别的版本
REVERSE = os.environ.get('SFS_SRC') or os.path.join(ROOT, '..', 'PCSFS_Reverse17', 'decompiled_cs')

pat = re.compile(r'HarmonyPatch\(\s*typeof\(\s*([A-Za-z0-9_]+)\s*\)\s*,\s*"([A-Za-z0-9_]+)"\s*\)')
decl = re.compile(r'^\s*(?:public|internal|private|protected)?\s*(?:static\s+|sealed\s+|abstract\s+|partial\s+)*(?:class|struct)\s+([A-Za-z0-9_]+)', re.M)

def main():
    src = glob.glob(os.path.join(ROOT, '**', '*.cs'), recursive=True)
    src = [f for f in src if os.sep + 'obj' + os.sep not in f and os.sep + 'tools' + os.sep not in f]
    patches = []
    for f in src:
        s = io.open(f, encoding='utf-8', errors='ignore').read()
        for m in pat.finditer(s):
            patches.append((f, m.group(1), m.group(2)))

    typefiles = {}
    for f in glob.glob(os.path.join(REVERSE, '**', '*.cs'), recursive=True):
        s = io.open(f, encoding='utf-8', errors='ignore').read()
        for m in decl.finditer(s):
            typefiles.setdefault(m.group(1), f)

    problems, getter_ok = [], []
    for f, typ, meth in patches:
        tf = typefiles.get(typ)
        if tf is None:
            problems.append((f, typ, meth, 'TYPE NOT FOUND'))
            continue
        s = io.open(tf, encoding='utf-8', errors='ignore').read()
        if re.search(r'\b' + re.escape(meth) + r'\s*\(', s):
            continue
        # 表达式-bodied 属性会编译成 get_X / set_X，Harmony 能定位，不算问题
        prop = re.search(r'\b' + re.escape(meth[4:]) + r'\b\s*(=>|\{)', s) if meth.startswith('get_') else None
        if prop:
            getter_ok.append((typ, meth)); continue
        problems.append((f, typ, meth, 'METHOD NOT FOUND -> ' + os.path.basename(tf)))

    print('patch targets:', len(patches), '| types indexed:', len(typefiles),
          '| property getters (ok):', len(getter_ok))
    if problems:
        print('\n!!! BROKEN PATCH TARGETS (会导致整个模组加载失败):')
        for f, typ, meth, why in problems:
            print('   %s: %s.%s  -> %s' % (os.path.basename(f), typ, meth, why))
        return 1
    print('\nAll patch targets exist.')
    return 0

if __name__ == '__main__':
    sys.exit(main())
