'use strict';
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

const repo = path.resolve(__dirname, '..');
const zhPath = path.join(repo, 'src/Data/mission_names.json');
const enPath = path.join(repo, 'src/Data/mission_names_en.json');
const legacy = ['0001c101', '026fbf14', '28dc0896', 'a3e68742', 'c17a6e70', 'c62342f1', 'cf059878'];
const legacySet = new Set(legacy);
const zhPrefix = /^(闪电战|突击行动)：/;
const enPrefix = /^(Blitz|Commando): /;

function usage() {
  return [
    'Usage: node tools/build-mission-names.js --strings <dir> --missions-lua <file> [--apply] [--report <file>]',
    '',
    'Inputs:',
    '  --strings       directory holding strings_missions_{us,cn,tc}.strings.json from filediver',
    '  --missions-lua  HD2Runtime domains/missions.lua (pin a commit and keep a local copy)',
    'Options:',
    '  --apply         write src/Data/mission_names.json and mission_names_en.json (default: dry run)',
    '  --report        diff report path (default: docs/research/mission-name-filediver-diff.md)',
  ].join('\n');
}

function parseArgs(argv) {
  const o = {};
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--apply') o.apply = true;
    else if (a === '--help' || a === '-h') o.help = true;
    else if (a.startsWith('--')) {
      const key = a.slice(2);
      if (!argv[i + 1]) throw new Error('missing value for ' + a);
      o[key] = argv[++i];
    } else throw new Error('unknown argument: ' + a);
  }
  if (!o.help && (!o.strings || !o['missions-lua'])) throw new Error('--strings and --missions-lua are required');
  return o;
}

function sha256(file) {
  return crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');
}

function parseLua(luaFile) {
  const text = fs.readFileSync(luaFile, 'utf8');
  const re = /\["id"\]="([a-z_]+\/([0-9a-f]{8}))",\["name"\]="([^"]*)",\["faction"\]="([^"]*)",\["nameText"\]=\{\["name"\]=(\d+),\["description"\]=(\d+)\},\["nameSource"\]="([^"]*)"/g;
  const recs = {};
  let m;
  while ((m = re.exec(text))) {
    recs[m[2]] = { fullId: m[1], name: m[3], nameId: +m[5], source: m[7] };
  }
  return recs;
}

function loadTable(dir, lang) {
  const file = path.join(dir, `strings_missions_${lang}.strings.json`);
  const j = JSON.parse(fs.readFileSync(file, 'utf8'));
  const map = {};
  for (const it of j.Items) map[it.Key] = it.Value;
  return { map, file, count: j.Items.length };
}

const MANUAL = [
  { hash: 'a6503b8e', zh: '没收资产', en: 'Confiscate Assets', tc: '沒收物資', id: 3141709354,
    note: 'User-reported in-game name matched by value to official strings_missions_cn (Key 3141709354, us = CONFISCATE ASSETS); absent from HD2Runtime and game.dll static bytes.' },
];

// official strings_missions_cn has no entry for these text IDs; the name comes from upstream
// HD2LobbyBrowser V35 instead, and official text wins again if the game ever adds one
const UPSTREAM_ZH = {
  '5b633ea7': '中和异常遗物',
};

const norm = s => (s || '').toLowerCase().replace(/\s+/g, ' ').trim();
const stripEnPrefix = s => (s || '').replace(/^(Blitz|Commando): /i, '').trim();
const usable = s => typeof s === 'string' && s.trim() !== '' && !/^#ERROR|^#MISSING|^<c=/i.test(s);

function writeJson(file, originalText, data) {
  const seen = new Set();
  const lines = originalText.replace(/\n$/, '').split('\n').map(line => {
    const m = /^(\s*)"([0-9a-f]{8})"\s*:\s*"((?:[^"\\]|\\.)*)"(,?)\s*$/.exec(line);
    if (!m || !Object.prototype.hasOwnProperty.call(data, m[2])) return line;
    seen.add(m[2]);
    return `${m[1]}"${m[2]}": ${JSON.stringify(data[m[2]])}${m[4]}`;
  });
  for (const k of Object.keys(data)) {
    if (!seen.has(k)) lines.splice(lines.length - 1, 0, ` "${k}": ${JSON.stringify(data[k])}`);
  }
  fs.writeFileSync(file, lines.join('\n') + '\n', 'utf8');
}

function main() {
  const o = parseArgs(process.argv.slice(2));
  if (o.help) { console.log(usage()); return; }

  const lua = o['missions-lua'];
  const runtime = parseLua(lua);
  const us = loadTable(o.strings, 'us');
  const cn = loadTable(o.strings, 'cn');
  const tc = loadTable(o.strings, 'tc');
  const zhText = fs.readFileSync(zhPath, 'utf8');
  const enText = fs.readFileSync(enPath, 'utf8');
  const zh = JSON.parse(zhText);
  const en = JSON.parse(enText);
  const nextZh = { ...zh };
  const nextEn = { ...en };
  const changes = [];
  const stats = { legacy: 0, zh: 0, fallback: 0, en: 0, unchanged: 0, noOfficialText: 0, manual: 0 };

  for (const m of MANUAL) {
    if (nextZh[m.hash] !== m.zh || nextEn[m.hash] !== m.en) stats.manual++;
    nextZh[m.hash] = m.zh;
    nextEn[m.hash] = m.en;
  }

  for (const hash of Object.keys(zh)) {
    if (legacySet.has(hash)) { stats.legacy++; continue; }
    const r = runtime[hash];
    if (!r || r.source !== 'game_text') { stats.noOfficialText++; continue; }
    const id = r.nameId;
    const gameEn = us.map[id];
    const gameCn = cn.map[id];
    const gameTc = tc.map[id];

    if (usable(gameCn)) {
      let v = gameCn;
      const prefix = zhPrefix.exec(zh[hash] || '');
      const cnPrefix = zhPrefix.exec(v);
      if (prefix && !cnPrefix) v = prefix[0] + v;
      if (norm(v) !== norm(zh[hash])) {
        nextZh[hash] = v;
        stats.zh++;
        changes.push({ hash, field: 'zh', from: zh[hash], to: v, id, tc: gameTc, source: 'cn' });
      }
    } else if (UPSTREAM_ZH[hash]) {
      const v = UPSTREAM_ZH[hash];
      if (norm(v) !== norm(zh[hash])) {
        nextZh[hash] = v;
        stats.fallback++;
        changes.push({ hash, field: 'zh', from: zh[hash], to: v, id, tc: gameTc, source: 'upstream V35' });
      }
    } else stats.noOfficialText++;

    if (usable(gameEn) && usable(r.name)) {
      const a = stripEnPrefix(en[hash]);
      const b = stripEnPrefix(r.name);
      const c = stripEnPrefix(gameEn);
      const onlyCaseOrPrefix = norm(a) === norm(b) || norm(a) === norm(c);
      if (!onlyCaseOrPrefix) {
        const prefix = enPrefix.exec(en[hash] || '');
        let v = r.name;
        if (prefix && !enPrefix.test(v)) v = prefix[0] + v;
        if (norm(v) !== norm(en[hash])) {
          nextEn[hash] = v;
          stats.en++;
          changes.push({ hash, field: 'en', from: en[hash], to: v, id, tc: gameTc, source: 'us + HD2Runtime.name' });
        }
      }
    }
  }
  for (const hash of Object.keys(zh)) if (nextZh[hash] === zh[hash] && nextEn[hash] === en[hash]) stats.unchanged++;

  const report = o.report || path.join(repo, 'docs/research/mission-name-filediver-diff.md');
  const lines = [
    '# Mission name table refresh — generated diff',
    '',
    `Generated: ${new Date().toISOString()}`,
    '',
    '## Inputs',
    '',
    `- filediver string tables: \`${path.relative(repo, o.strings) || o.strings}\` (us ${us.count}, cn ${cn.count}, tc ${tc.count} items)`,
    `- HD2Runtime missions.lua: \`${lua}\` (SHA-256 \`${sha256(lua)}\`)`,
    `- Mission tables: \`src/Data/mission_names.json\`, \`src/Data/mission_names_en.json\``,
    '- Name mapping: HD2Runtime `domains/missions.lua` (`nameText.name` = text ID) joined to filediver `strings_missions_*.strings.json` (`Key`). Credits: SkyeShade/HD2Runtime and xypwn/filediver.',
    '',
    '## Result',
    '',
    `- Plugin keys: ${Object.keys(zh).length} (kept unchanged)`,
    `- Legacy hashes kept verbatim: ${stats.legacy} (${legacy.join(', ')})`,
    `- Chinese names replaced with official game text: ${stats.zh}`,
    `- Chinese names filled from upstream V35 (no official text): ${stats.fallback}`,
    `- English names replaced with HD2Runtime game-derived text: ${stats.en}`,
    `- No usable official text, kept: ${stats.noOfficialText}`,
    `- Manual additions: ${stats.manual}`,
    `- Unchanged entries: ${stats.unchanged}`,
    `- Total cell changes: ${changes.length}`,
    '',
    '## Changes',
    '',
    '| hash | field | old | new | text ID | game tc | source |',
    '|---|---|---|---|---|---|---|',
  ];
  for (const c of changes) lines.push(`| ${c.hash} | ${c.field} | ${c.from} | ${c.to} | ${c.id} | ${c.tc || ''} | ${c.source} |`);
  lines.push('', '## Manual additions', '', '| hash | zh | en | tc | text ID | source |', '|---|---|---|---|---|---|');
  for (const m of MANUAL) lines.push(`| ${m.hash} | ${m.zh} | ${m.en} | ${m.tc} | ${m.id} | ${m.note} |`);
  lines.push('', '## Upstream fallbacks', '', '| hash | zh | text ID | source |', '|---|---|---|---|');
  for (const hash of Object.keys(UPSTREAM_ZH)) {
    const r = runtime[hash] || {};
    lines.push(`| ${hash} | ${UPSTREAM_ZH[hash]} | ${r.nameId || ''} | upstream HD2LobbyBrowser V35; official strings_missions_cn has no usable entry, official text wins if one is added |`);
  }
  lines.push('');
  fs.mkdirSync(path.dirname(report), { recursive: true });
  fs.writeFileSync(report, lines.join('\n'), 'utf8');
  console.log(lines.slice(8, 18).join('\n'));
  console.log('diff report:', path.relative(repo, report));

  if (o.apply) {
    writeJson(zhPath, zhText, nextZh);
    writeJson(enPath, enText, nextEn);
    console.log('applied to', path.relative(repo, zhPath), 'and', path.relative(repo, enPath));
  } else {
    console.log('dry run; pass --apply to write the tables');
  }
}

main();
