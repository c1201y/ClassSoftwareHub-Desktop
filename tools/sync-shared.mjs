#!/usr/bin/env node
// 两版共享层同步：按文件哈希比对，报告漂移或把源目录覆盖到目标目录。
//
//   node tools/sync-shared.mjs --check
//   node tools/sync-shared.mjs --apply
//
// 默认路径：桌面版 = <仓库>/Shared，Win7 版 = <Win7 仓库>/src/Shared。
// 可用 --source / --target 覆盖。
//
// 退出码：0 = 一致（或已同步）；1 = 存在漂移；2 = 用法错误。

import { createHash } from 'node:crypto';
import { readdir, readFile, writeFile, mkdir, stat } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { dirname, join, relative, resolve, isAbsolute } from 'node:path';

const DEFAULT_SOURCE = 'Shared';
const DEFAULT_TARGET = 'E:/ClassSoftwareHub-Win7/src/Shared';

function parseArgs(argv) {
  const out = { mode: 'check', source: DEFAULT_SOURCE, target: DEFAULT_TARGET };
  for (let i = 0; i < argv.length; i += 1) {
    const a = argv[i];
    if (a === '--check') out.mode = 'check';
    else if (a === '--apply') out.mode = 'apply';
    else if (a === '--source') out.source = argv[++i];
    else if (a === '--target') out.target = argv[++i];
    else if (a === '--help' || a === '-h') out.mode = 'help';
    else {
      console.error(`未知参数：${a}`);
      process.exit(2);
    }
  }
  return out;
}

async function walk(root) {
  const files = [];
  const stack = [root];
  while (stack.length) {
    const dir = stack.pop();
    let entries;
    try {
      entries = await readdir(dir, { withFileTypes: true });
    } catch {
      continue;
    }
    for (const e of entries) {
      const full = join(dir, e.name);
      if (e.isDirectory()) stack.push(full);
      else if (e.isFile()) files.push(full);
    }
  }
  return files;
}

function digest(buf) {
  return createHash('sha256').update(buf).digest('hex');
}

async function readTree(root) {
  if (!existsSync(root)) return null;
  const map = new Map();
  for (const file of await walk(root)) {
    const rel = relative(root, file).replaceAll('\\', '/');
    map.set(rel, digest(await readFile(file)));
  }
  return map;
}

const args = parseArgs(process.argv.slice(2));

if (args.mode === 'help') {
  console.log('用法：node tools/sync-shared.mjs [--check|--apply] [--source 目录] [--target 目录]');
  process.exit(0);
}

const sourceDir = resolve(args.source);
const targetDir = resolve(args.target);

if (!isAbsolute(sourceDir) || !isAbsolute(targetDir)) {
  console.error('路径必须能解析成绝对路径。');
  process.exit(2);
}

if (!existsSync(sourceDir)) {
  console.error(`源目录不存在：${sourceDir}`);
  process.exit(2);
}

const src = await readTree(sourceDir);
let dst = await readTree(targetDir);

// 目标目录不存在：check 模式直接报错退出；apply 模式当成空目录，由下面的写入建出来
if (dst === null) {
  if (args.mode === 'check') {
    console.error(`目标目录不存在：${targetDir}`);
    console.error('先用 --apply 建出来，或确认 Win7 仓库路径。');
    process.exit(1);
  }
  dst = new Map();
}

const onlySource = [];
const onlyTarget = [];
const changed = [];

for (const [rel, hash] of src) {
  if (!dst.has(rel)) onlySource.push(rel);
  else if (dst.get(rel) !== hash) changed.push(rel);
}
for (const rel of dst.keys()) {
  if (!src.has(rel)) onlyTarget.push(rel);
}

const drift = onlySource.length + onlyTarget.length + changed.length;
console.log(`源：${sourceDir}（${src.size} 个文件）`);
console.log(`目标：${targetDir}（${dst.size} 个文件）`);

if (drift === 0) {
  console.log('一致：两份共享层完全相同。');
  process.exit(0);
}

console.log('');
if (onlySource.length) console.log(`只在源侧（${onlySource.length}）：\n  ${onlySource.join('\n  ')}`);
if (onlyTarget.length) console.log(`只在目标侧（${onlyTarget.length}）：\n  ${onlyTarget.join('\n  ')}`);
if (changed.length) console.log(`内容不同（${changed.length}）：\n  ${changed.join('\n  ')}`);

if (args.mode === 'check') {
  console.log('\n只检查，未改动任何文件。确认无误后加 --apply。');
  process.exit(1);
}

for (const rel of [...onlySource, ...changed]) {
  const from = join(sourceDir, rel);
  const to = join(targetDir, rel);
  await mkdir(dirname(to), { recursive: true });
  await writeFile(to, await readFile(from));
  console.log(`已写入 ${rel}`);
}

if (onlyTarget.length) {
  console.log('\n目标侧多出的文件没有被删除（避免误删对方仓库的本地改动）：');
  console.log(`  ${onlyTarget.join('\n  ')}`);
}

console.log('\n同步完成。两边都要重新编译确认。');
