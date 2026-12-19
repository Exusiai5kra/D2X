// Only include PRs whose merge commit is actually in the build, not all PRs closed by date.
import { execFileSync } from 'node:child_process';

const repo = 'ExusiaiSkraCovenant/D2X';
const url = 'https://github.com/' + repo;
const api = path => JSON.parse(execFileSync('gh', ['api', 'repos/' + repo + '/' + path],
    { encoding: 'utf8', maxBuffer: 16 * 1024 * 1024 }));
const git = (...args) => execFileSync('git', args, { encoding: 'utf8' }).trim();

export function classify(pr) {
    const labels = new Set(pr.labels.map(label => label.name.toLowerCase()));
    if (labels.has('skip-changelog') || labels.has('documentation') ||
        pr.user?.type === 'Bot' || pr.user?.login?.endsWith('[bot]') ||
        /^release\//.test(pr.head?.ref ?? '') || pr.head?.ref === 'preview' && pr.base.ref === 'main') return null;
    if (labels.has('feature')) return 'feature';
    if (['bug', 'performance', 'enhancement'].some(label => labels.has(label))) return 'fix';
    if (/^(docs|ci|chore|test)(\(.+?\))?[：:]|^(文档|更新说明|准备发布)/i.test(pr.title)) return null;
    return /^(feat(?:\(.+?\))?[：:]|新增|增加|支持|添加|加入)/i.test(pr.title) ? 'feature' : 'fix';
}

function titleOf(title) {
    // PR titles are untrusted Markdown. Do not forward mentions, links or HTML.
    return title.replace(/^(?:fix|feat|perf|refactor)(?:\(.+?\))?[：:]\s*/i, '')
        .replace(/[\u0000-\u001f\u007f\u202a-\u202e\u2066-\u2069]/g, ' ')
        .replaceAll('@', '＠').replaceAll('#', '＃').replaceAll('<', '＜').replaceAll('>', '＞')
        .replace(/https?:\/\//gi, '网址：').replace(/[\\[\]()*_`~|]/g, '\\$&').trim();
}

export function render(prs, commits, manual = '') {
    const groups = new Map(['🛠️ 修复与优化', '✨ 新功能', '👷 构建者'].map(h => [h, []]));
    const [fixes, features, people] = groups.values();
    const credits = new Map(), seen = new Set(), parts = manual.split(/^### /m);
    const intro = parts.shift().trim();
    for (const part of parts) {
        const [name, ...lines] = part.trim().split('\n');
        groups.get(name).push(...lines.filter(Boolean));
    }
    for (const pr of [...prs].sort((a,b) => a.number - b.number)) {
        if (!pr.merged_at || !commits.has(pr.merge_commit_sha) ||
            !['main','preview'].includes(pr.base.ref) || seen.has(pr.number)) continue;
        seen.add(pr.number);
        const kind = classify(pr);
        if (!kind) continue;
        const ref = url + '/pull/' + pr.number;
        const link = '[#' + pr.number + '](' + ref + ')';
        const title = titleOf(pr.title) || '更新';
        if (![...fixes, ...features].some(line => line.includes('(' + ref + ')')))
            (kind === 'feature' ? features : fixes).push('- ' + title + '（' + link + '）');
        const login = pr.user?.login;
        if (!login || !/^[a-z0-9-]+$/i.test(login)) continue;
        const key = login.toLowerCase();
        if (!credits.has(key)) credits.set(key, { login, items: [] });
        credits.get(key).items.push({ title, link, ref });
    }
    for (const [key, { login, items }] of credits) {
        const i = people.findIndex(line => line.toLowerCase().startsWith('- [@' + key + ']('));
        if (i >= 0) {
            const extra = items.filter(it => !people[i].includes('(' + it.ref + ')'));
            if (extra.length) people[i] += '；' + extra.map(it => it.title + ' ' + it.link).join('、');
        } else {
            people.push('- [@' + login + '](https://github.com/' + login + ') — ' +
                items[0].title + (items.length > 1 ? ' 等 ' + items.length + ' 项' : '') +
                '（' + items.map(it => it.link).join('、') + '）');
        }
    }
    const sections = [...groups].filter(([, lines]) => lines.length)
        .map(([heading, lines]) => '### ' + heading + '\n\n' + lines.join('\n'));
    return [intro, ...sections].filter(Boolean).join('\n\n');
}

export function collect(version, manual, request = api, run = git) {
    const tags = run('tag', '--merged', 'HEAD', '--sort=-version:refname').split('\n');
    const base = tags.find(tag => /^v\d+\.\d+\.\d+$/.test(tag) && tag !== 'v' + version);
    if (!base) throw new Error('未找到可达的上一正式版本标签，请检查 checkout 是否拉取了完整历史');
    const commits = new Set(run('rev-list', base + '..HEAD').split('\n').filter(Boolean));
    const prs = [];
    for (let page = 1; commits.size; page++) {
        const rows = request('pulls?state=closed&per_page=100&page=' + page);
        if (!Array.isArray(rows)) throw new Error('GitHub 未返回 PR 列表');
        prs.push(...rows.filter(row => commits.has(row.merge_commit_sha)));
        if (rows.length < 100) break;
    }
    const body = render(prs, commits, manual);
    const compare = '[完整变更](' + url + '/compare/' + base + '...v' + version + ')';
    return [body, compare].filter(Boolean).join('\n\n');
}
