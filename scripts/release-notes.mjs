// Validate optional editorial notes; collect PRs only in the publication jobs.
import { collect } from './pr-notes.mjs';
import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const repo = 'https://github.com/Exusiai5kra/D2X';
const sections = ['🛠️ 修复与优化', '✨ 新功能', '👷 构建者'];
const versionPattern = /^\d+\.\d+\.\d+(?:-preview\.\d+)?$/;
const reference = /\[[^\]]+\]\(https:\/\/github\.com\/Exusiai5kra\/D2X\/(?:pull\/[1-9]\d*|commit\/[0-9a-f]{7,40})\)/;
const read = path => readFileSync(path, 'utf8').replace(/^\uFEFF/, '').replace(/\r\n/g, '\n').trim();
const [mode, version, output] = process.argv.slice(2);
function requireThat(ok, message) {
    if (!ok) throw new Error(message);
}
function validate(body, name) {
    if (!body && name === '未发布') return;
    let current = -1, count = 0;
    const contributors = new Set();
    for (const line of body.split('\n').map(s => s.trim()).filter(Boolean)) {
        const error = reason => name + ': ' + reason + ' → ' + line;
        if (line.startsWith('#')) {
            const next = sections.findIndex(s => line === '### ' + s);
            requireThat(next > current, error('板块未知、重复或顺序错误'));
            requireThat(current < 0 || count, error('前一板块为空'));
            current = next;
            count = 0;
        } else if (current < 0) {
            requireThat(!line.startsWith('- '), error('条目缺少板块'));
        } else {
            const concrete = text => {
                const content = text.replace(reference, '').replace(/[（）()。 ·]/g, '').trim();
                return content && !/^(?:暂无|无|待补充|TODO|TBD)$/i.test(content);
            };
            requireThat(line.startsWith('- ') && reference.test(line) && concrete(line.slice(2)),
                error('请填写具体改动及 PR / 提交链接'));
            if (current === 2) {
                const author = line.match(/^- \[@([a-z\d-]+)\]\(https:\/\/github\.com\/\1\) — (.+)$/i);
                // Preserve the published 1.1.0 credits. New credits list only the author and PRs.
                const validCredit = link => {
                    const number = link.match(/^\[#([1-9]\d*)\]/)?.[1];
                    return number && link === '[#' + number + '](' + repo + '/pull/' + number + ')';
                };
                requireThat(author && (name === '1.1.0' ? concrete(author[2]) : author[2].split('、').every(validCredit)),
                    error('构建者只列账号和对应 PR 链接，多个链接用「、」分隔'));
                const key = author[1].toLowerCase();
                requireThat(!contributors.has(key), error('同一构建者请合并为一条'));
                contributors.add(key);
            }
            count++;
        }
    }
    requireThat(count > 0, name + ': 缺少具体条目或末尾板块为空');
}

const notes = new Map();
const history = read('CHANGELOG.md').split(/^## /m).slice(1);
requireThat(history[0]?.split('\n')[0].trim() === '未发布', '缺少首个「## 未发布」');
for (const block of history) {
    const [title, ...lines] = block.trim().split('\n');
    if (title === 'D2X 1.0.0 · 首个正式版') break; // Preserve the original 1.0.0 and earlier releases.
    const name = title === '未发布' ? title : title.match(/^D2X (\S+)(?: · .+)?$/)?.[1];
    requireThat(name === '未发布' || versionPattern.test(name), '版本标题格式错误: ' + title);
    requireThat(!notes.has(name), '重复版本: ' + name);
    const body = lines.join('\n').trim();
    validate(body, name);
    notes.set(name, { body, text: '## ' + block.trim() });
}

const dir = 'docs/releases';
if (mode === 'check') {
    if (version) requireThat(versionPattern.test(version), '无效版本: ' + version);
    for (const file of readdirSync(dir)) {
        if (file.endsWith('.md') && file !== '1.0.0.md')
            requireThat(notes.has(file.slice(0, -3)), 'CHANGELOG 缺少版本: ' + file);
    }
    for (const [name, note] of notes) {
        if (name !== '未发布')
            requireThat(read(join(dir, name + '.md')) === note.text, name + ': 发布说明与 CHANGELOG 不一致');
    }
    console.log('Release notes OK: ' + [...notes.keys()].join(', '));
} else if (mode === 'write') {
    requireThat(versionPattern.test(version) && notes.has(version), '请先在 CHANGELOG 添加对应版本');
    writeFileSync(join(dir, version + '.md'), notes.get(version).text + '\n');
} else if (mode === 'preview' || mode === 'publish') {
    requireThat(versionPattern.test(version) && output, '请指定版本号和输出路径');
    const nightly = mode === 'preview';
    requireThat(!nightly || version.includes('-preview.'), '预览版版本号不正确');
    const entry = notes.get(nightly ? '未发布' : version);
    const heading = entry?.text.split('\n')[0] ?? '## D2X ' + version;
    const intro = version.includes('-preview.') ?
        '预览版 · 在「软件设置 → 关于 → 更新渠道」选择「预览版（含正式版）」。' : '';
    const body = collect(version, entry?.body);
    const text = [nightly ? '## D2X ' + version : heading, intro, body].filter(Boolean).join('\n\n');
    requireThat([...text].length <= 125000, '发布说明过长，请精简后再发布');
    writeFileSync(output, text + '\n');
} else {
    throw new Error('Usage: node scripts/release-notes.mjs check [version] | write <version> | preview|publish <version> <output>');
}
