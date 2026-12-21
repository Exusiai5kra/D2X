import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { classify, collect, render } from '../../scripts/pr-notes.mjs';

const pr = (number, label = 'bug', title = '修复提示黑框') => ({
    number, title, labels: label ? [{ name: label }] : [],
    user: { login: 'Example', type: 'User' }, merged_at: '2026-01-01', merge_commit_sha: 'included',
    base: { ref: 'preview' }, head: { ref: 'fix/notice' }
});
const run = (rows, manual) => render(rows, new Set(['included']), manual);
test('labels, fallback and hidden sections', () => {
    for (const label of ['bug', 'enhancement', 'performance']) assert.equal(classify(pr(1, label)), 'fix');
    for (const label of ['documentation', 'skip-changelog']) assert.equal(run([pr(1, label)]), '');
    assert.equal(classify(pr(2, '', '新增电量显示')), 'feature');
    assert.equal(classify(pr(3, '', 'fix: 修复退出')), 'fix');
    assert.doesNotMatch(run([pr(2, 'feature')]), /修复与优化/);
    assert.doesNotMatch(run([pr(1)]), /新功能/);
});
test('only merged reachable PRs to main and preview; omit bots and promotion PRs', () => {
    for (const change of [{ merged_at: null }, { merge_commit_sha: 'elsewhere' }, { base: { ref: 'other' } },
        { user: { type: 'Bot' } }, { head: { ref: 'release/1.1.0' } },
        { head: { ref: 'preview' }, base: { ref: 'main' } }])
        assert.equal(run([{ ...pr(1), ...change }]), '');
});
test('order, duplicate PRs, contributor grouping and profile links', () => {
    const text = run([pr(1, 'feature', '新增电量显示'), pr(2), pr(2)]);
    assert.ok(text.indexOf('修复与优化') < text.indexOf('新功能') && text.indexOf('新功能') < text.indexOf('构建者'));
    assert.equal(text.match(/@Example/g).length, 1);
    assert.equal(text.match(/pull\/2\)/g).length, 2);
    assert.match(text, /https:\/\/github.com\/Example/);
});
test('credits contain only the account and matching PR links, even for one PR', t => {
    const script = fileURLToPath(new URL('../../scripts/release-notes.mjs', import.meta.url));
    const cwd = mkdtempSync(join(tmpdir(), 'd2x-notes-'));
    t.after(() => rmSync(cwd, { recursive: true, force: true }));
    mkdirSync(join(cwd, 'docs/releases'), { recursive: true });
    const check = body => {
        writeFileSync(join(cwd, 'CHANGELOG.md'), '## 未发布\n\n' + body);
        return execFileSync(process.execPath, [script, 'check'], { cwd, encoding: 'utf8', stdio: 'pipe' });
    };
    const credit = '- [@Example](https://github.com/Example) — ';
    const link = n => '[#' + n + '](https://github.com/Exusiai5kra/D2X/pull/' + n + ')';
    const single = run([pr(1)]);
    assert.ok(single.endsWith(credit + link(1)));
    assert.match(check(single), /Release notes OK/);
    const merged = run([pr(1), pr(2)], single);
    assert.ok(merged.endsWith(credit + link(1) + '、' + link(2)));
    assert.match(check(merged), /Release notes OK/);
    for (const value of ['说明 ' + link(1), link(1).replace('#1', '#2'), ''])
        assert.throws(() => check('### 👷 构建者\n\n' + credit + value), /构建者|请填写/);
});
test('manual overrides, deleted accounts and unsafe Markdown', () => {
    const custom = '### 🛠️ 修复与优化\n\n- 更准确的说明（[#1](https://github.com/Exusiai5kra/D2X/pull/1)）';
    assert.equal(run([{ ...pr(1), user: null }], custom), custom);
    const text = run([pr(3, 'bug', '修复\n### @user <img> [链接](https://example.org)')]);
    assert.doesNotMatch(text, /@user|<img>|https:\/\/example.org|\n### @/);
});
test('use previous stable as base, paginate and fail closed on API error', () => {
    const git = (cmd, range) => {
        if (cmd === 'tag') return 'v1.1.0\nv1.1.0-preview.4\nv1.0.0';
        assert.equal(range, 'v1.0.0..HEAD');
        return 'included';
    };
    const fetchPage = path => path.endsWith('page=1') ? Array(100).fill({}) : [pr(4)];
    for (const v of ['1.1.0', '1.1.0-preview.8']) {
        const text = collect(v, '', fetchPage, v === '1.1.0' ? git :
            (cmd, range) => cmd === 'tag' ? 'v1.1.0-preview.4\nv1.0.0' : git(cmd, range));
        assert.ok(text.includes('pull/4') && text.includes('compare/v1.0.0...v' + v));
    }
    assert.throws(() => collect('1.1.0', '', () => null, git));
});
