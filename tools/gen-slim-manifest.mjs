// 生成瘦包的「运行时差异清单」：完整包负载里有、瘦包负载里没有的相对路径。
// 安装器只按这份清单移走旧运行时文件（完整包 → 瘦包迁移），不递归清空目录、不碰用户文件。
//
// 用法（在仓库根目录）：
//   node tools/gen-slim-manifest.mjs dist/app dist/app-slim dist/runtime-leftovers.txt
//
// 参数：<完整包负载目录> <瘦包负载目录> <输出清单文件>
// 约定：输出每行一个以反斜杠分隔的相对路径，按字典序排序，UTF-8（无 BOM）。

import { createHash } from 'node:crypto';
import { readdir, writeFile, mkdir, readFile } from 'node:fs/promises';
import { resolve, dirname, relative, sep } from 'node:path';

const [fullDirArg, slimDirArg, outFileArg] = process.argv.slice(2);
if (!fullDirArg || !slimDirArg || !outFileArg) {
  console.error('用法：node tools/gen-slim-manifest.mjs <完整包负载目录> <瘦包负载目录> <输出清单文件>');
  process.exit(1);
}

const fullDir = resolve(fullDirArg);
const slimDir = resolve(slimDirArg);
const outFile = resolve(outFileArg);

async function listFiles(root) {
  const out = [];
  async function walk(dir) {
    let entries;
    try {
      entries = await readdir(dir, { withFileTypes: true });
    } catch (err) {
      if (err && err.code === 'ENOENT') {
        console.error(`目录不存在：${dir}`);
        process.exit(1);
      }
      throw err;
    }
    for (const entry of entries) {
      const abs = `${dir}${sep}${entry.name}`;
      if (entry.isSymbolicLink()) throw Error("负载中不允许链接 " + abs);
      if (entry.isDirectory()) await walk(abs);
      else if (entry.isFile()) out.push(relative(root, abs).split(sep).join('\\'));
    }
  }
  await walk(root);
  return out;
}

const full = await listFiles(fullDir);
const slim = await listFiles(slimDir);
if (full.length === 0) {
  console.error(`完整包负载目录为空：${fullDir}`);
  process.exit(1);
}

for (const [dir, names, fullMode] of [[fullDir,full,true],[slimDir,slim,false]]) {
  const keys = new Set(names.map(p => p.toLowerCase()));
  if (keys.size !== names.length) throw Error('文件名大小写冲突');
  for (const name of ['ClassSoftwareHub.exe','ClassSoftwareHub.dll','ClassSoftwareHub.deps.json','ClassSoftwareHub.runtimeconfig.json']) {
    if (!keys.has(name.toLowerCase()) || !(await readFile(resolve(dir,name))).length) throw Error('负载不完整 ' + name);
  }
  const {runtimeOptions:r} = JSON.parse((await readFile(resolve(dir,'ClassSoftwareHub.runtimeconfig.json'),'utf8')).replace(/^\uFEFF/,''));
  if (!r || !(fullMode ? r.includedFrameworks : r.frameworks)?.length || (fullMode ? r.frameworks : r.includedFrameworks))
    throw Error('运行时配置与发布形态不符');
  for (const key of ['coreclr.dll','hostfxr.dll','hostpolicy.dll','system.private.corelib.dll','microsoft.ui.xaml.dll','microsoft.windowsappruntime.dll'])
    if (keys.has(key) !== fullMode) throw Error('运行库形态错误 ' + key);
}
const slimKeys = new Set(slim.map((p) => p.toLowerCase()));
const diff = full.filter((p) => !slimKeys.has(p.toLowerCase())).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));

// 清单只放相对路径；任何含 ..、绝对路径、盘符的条目都是上游目录结构异常，直接拒绝生成。
const bad = diff.find((p) => /^classsoftwarehub[.]/i.test(p) || !/^[a-z0-9._+\\-]+$/i.test(p) || p.startsWith('\\') || p.includes(':') || p.split('\\').includes('..') || p.length === 0);
if (bad) {
  console.error(`差异清单出现非法路径（${bad}），已中止。`);
  process.exit(1);
}
if (diff.length === 0) {
  console.error('两份负载没有差异，拒绝生成空清单。');
  process.exit(1);
}

await mkdir(dirname(outFile), { recursive: true });
// 用瘦包根目录清单识别会被覆盖的文件，避免遗漏历史版本独有的运行库。
const rows = slim.filter(p => !p.includes('\\') && /\.dll$/i.test(p)).map(p => '=' + p).sort();
for (const p of diff) {
  const digest = createHash('sha256').update(await readFile(resolve(fullDir,...p.split('\\')))).digest('hex');
  rows.push(digest + '|' + p);
}
await writeFile(outFile, rows.join('\r\n') + '\r\n', 'utf8');
console.log(`完整包 ${full.length} 个文件，瘦包 ${slim.length} 个文件，差异 ${diff.length} 个 → ${outFile}`);
