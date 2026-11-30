// After a launcher release (vX.Y.Z) is published or a server deploy (server-X.Y.Z) succeeded: tell the Discord forum threads of what reached players (docs/deploy.md, "Discord threads at release").
// The range is the commits from the previous tag of the same kind to TAG; each commit's merged pull requests and the issues they close hold the thread links, and the pull request's files say which side it changed.
// Env: DISCORD_BOT_TOKEN, DISCORD_GUILD_ID (either missing: a notice and exit 0), GH_TOKEN, GITHUB_REPOSITORY, TAG (vX.Y.Z or server-X.Y.Z), FROM (optional: the range starts at this tag instead).
// Needs Node 20+ (fetch), no packages.
import { pathToFileURL } from 'node:url';
import { setTimeout as sleep } from 'node:timers/promises';

const { DISCORD_BOT_TOKEN: token, DISCORD_GUILD_ID: guild, GH_TOKEN: ghToken, GITHUB_REPOSITORY: repo, TAG: tag = '', FROM: fromTag } = process.env;
const DISCORD = 'https://discord.com/api/v10';
const GITHUB = 'https://api.github.com';
const THREAD = 11, FORUM = 15;
const TRUSTED = ['OWNER', 'MEMBER', 'COLLABORATOR'];
const SUPPRESS_EMBEDS = 1 << 2;
const kind = tag.startsWith('server-') ? 'server' : 'launcher'; // the side this run ships

// forum name -> the tag of a resolved thread, and the word of the reply
const FORUMS = { 'bug-reports': { tag: 'Resolved', verb: 'Fixed' }, ideas: { tag: 'Done', verb: 'Done' } };
const STATUS = { 'bug-reports': ['Open', 'In progress', 'Resolved', "Won't fix"], ideas: ['Idea', 'Planned', 'Done', 'Not planned'] };

// the sides a pull request changed, from its files: the server and website go live with a server-X.Y.Z deploy, the launcher with a vX.Y.Z release; the shared projects ship in both; anything else (docs, tests, workflows) in neither
const SIDES = [
  [/^(server|src\/Web|deploy)\//, ['server']],
  [/^(src\/Launcher|tools\/backup)\//, ['launcher']],
  [/^src\/(Ui|Services|Restore)\//, ['server', 'launcher']],
];
export function sides(files) {
  const out = new Set();
  for (const f of files) for (const [re, s] of SIDES) if (re.test(f)) s.forEach((x) => out.add(x));
  return out;
}

// the reply of one side; verb is the forum's word (Fixed, Done); the version stays as plain text and nothing is a link
export function text(side, verb, version) {
  return side === 'server' ? `✅ ${verb}, it's live now. Nothing to install.` : `✅ ${verb} in the launcher (${version}). It updates itself the next time you open it.`;
}

// whether the bot already posted that side's reply in the thread (contents of its own messages): a re-run posts nothing twice, and a thread needing both sides is resolved once both are out
export function posted(contents, side, verb) {
  return contents.some((c) => (side === 'server' ? c === text(side, verb) : c.startsWith(`✅ ${verb} in the launcher (`)));
}

// no thread or issue id is logged: the log of a public repository is public
const scrub = (s) => s.replace(/\d{15,}/g, '<id>');

async function github(path, query) {
  const res = await fetch(path.startsWith('http') ? path : GITHUB + path, {
    method: query ? 'POST' : 'GET',
    headers: { Authorization: `Bearer ${ghToken}`, Accept: 'application/vnd.github+json', 'X-GitHub-Api-Version': '2022-11-28', 'User-Agent': 'discord-release-threads' },
    body: query && JSON.stringify(query),
  });
  if (!res.ok) throw new Error(`GitHub ${path.split('?')[0]}: ${res.status} ${(await res.text()).slice(0, 300)}`);
  return res.json();
}

async function discord(method, path, body) {
  for (let attempt = 0; ; attempt++) {
    const res = await fetch(DISCORD + path, {
      method,
      headers: { Authorization: `Bot ${token}`, 'Content-Type': 'application/json', 'User-Agent': `DiscordBot (https://github.com/${repo}, 1)` },
      body: body && JSON.stringify(body),
    });
    if (res.status === 429 && attempt < 5) {
      const { retry_after = 1 } = await res.json().catch(() => ({}));
      await sleep(Math.ceil(retry_after * 1000));
      continue;
    }
    if (!res.ok) throw new Error(`Discord ${method} ${scrub(path)}: ${res.status} ${(await res.text()).slice(0, 300)}`);
    return res.status === 204 ? null : res.json();
  }
}

const version = (t) => t.match(/^server-(\d+)\.(\d+)\.(\d+)$/)?.slice(1).map(Number);
const byVersion = (a, b) => a[0] - b[0] || a[1] - b[1] || a[2] - b[2];

// the tag before TAG: the highest lower server-X.Y.Z tag, or the stable release before it, newest first (drafts and prereleases are not what a player had)
async function previousTag() {
  if (kind === 'server') {
    const names = (await github(`/repos/${repo}/git/matching-refs/tags/server-`)).map((r) => r.ref.slice('refs/tags/'.length));
    return names.filter((t) => version(t) && byVersion(version(t), version(tag)) < 0).sort((a, b) => byVersion(version(b), version(a)))[0];
  }
  const stable = (await github(`/repos/${repo}/releases?per_page=100`)).filter((r) => !r.draft && !r.prerelease);
  const i = stable.findIndex((r) => r.tag_name === tag);
  if (i < 0) throw new Error(`no published release ${tag}`);
  return stable[i + 1]?.tag_name;
}

async function commitsOf(base) {
  const shas = [];
  for (let page = 1, total = 1; shas.length < total; page++) {
    const { commits, total_commits } = await github(`/repos/${repo}/compare/${encodeURIComponent(base)}...${encodeURIComponent(tag)}?per_page=100&page=${page}`);
    if (!commits.length) break;
    shas.push(...commits.map((c) => c.sha));
    total = total_commits;
  }
  return shas;
}

async function filesOf(pr) {
  const files = [];
  for (let page = 1; ; page++) {
    const batch = await github(`/repos/${repo}/pulls/${pr}/files?per_page=100&page=${page}`);
    files.push(...batch.map((f) => f.filename));
    if (batch.length < 100) return files;
  }
}

// the bodies that may hold a thread link, each with the sides its pull request changed: those of merged pull requests and of their closed issues, only when a maintainer opened them (anyone can edit their own body after the merge)
async function bodies() {
  const [owner, name] = repo.split('/');
  const main = (await github(`/repos/${repo}`)).default_branch;
  const base = fromTag || (await previousTag());
  if (!base) {
    console.log('::notice::No earlier release: nothing to compare');
    return [];
  }
  const prs = new Map();
  for (const sha of await commitsOf(base)) {
    for (const pr of await github(`/repos/${repo}/commits/${sha}/pulls`)) if (pr.merged_at && pr.base.ref === main) prs.set(pr.number, pr);
  }
  const out = [];
  let issues = 0;
  for (const pr of prs.values()) {
    const changed = sides(await filesOf(pr.number));
    if (!changed.size) {
      console.log(`Skipped pull request #${pr.number}: it changes neither the server nor the launcher`);
      continue;
    }
    if (TRUSTED.includes(pr.author_association)) out.push({ body: pr.body ?? '', sides: changed });
    const q = 'query($o:String!,$n:String!,$p:Int!){repository(owner:$o,name:$n){pullRequest(number:$p){closingIssuesReferences(first:50){nodes{body authorAssociation repository{nameWithOwner}}}}}}';
    const { data, errors } = await github(`${GITHUB}/graphql`, { query: q, variables: { o: owner, n: name, p: pr.number } });
    if (errors) throw new Error(`GitHub GraphQL: ${JSON.stringify(errors).slice(0, 300)}`);
    for (const i of data.repository.pullRequest.closingIssuesReferences.nodes) {
      if (i.repository.nameWithOwner.toLowerCase() !== repo.toLowerCase() || !TRUSTED.includes(i.authorAssociation)) continue;
      issues++;
      out.push({ body: i.body ?? '', sides: changed });
    }
  }
  console.log(`${kind === 'server' ? 'Deploy' : 'Release'} ${tag}: ${prs.size} merged pull request(s), ${issues} issue(s) they close from a maintainer`);
  return out;
}

// need: the sides the thread waits for (every pull request of the range that links it); this run posts its own side's reply, and resolves the thread once every side it needs is out
async function resolve(id, need, me) {
  const thread = await discord('GET', `/channels/${id}`);
  if (thread.type !== THREAD || thread.guild_id !== guild) return console.log('Skipped a link: not a thread of the server');
  const forum = await discord('GET', `/channels/${thread.parent_id}`);
  if (forum.type !== FORUM || !Object.hasOwn(FORUMS, forum.name)) return console.log('Skipped a link: not a thread of bug-reports or ideas');

  const { tag: done, verb } = FORUMS[forum.name];
  const target = forum.available_tags.find((t) => t.name === done);
  if (!target) throw new Error(`the forum ${forum.name} has no tag "${done}"`);
  if ((thread.applied_tags ?? []).includes(target.id)) return console.log(`Skipped a thread of ${forum.name}: already ${done}`);

  const mine = (await discord('GET', `/channels/${id}/messages?limit=100`)).filter((m) => m.author.id === me).map((m) => m.content);
  if (!posted(mine, kind, verb)) {
    await discord('POST', `/channels/${id}/messages`, { content: text(kind, verb, tag), allowed_mentions: { parse: [] }, flags: SUPPRESS_EMBEDS });
    mine.push(text(kind, verb, tag));
  }
  const waiting = [...need].filter((s) => !posted(mine, s, verb));
  if (waiting.length) return console.log(`Told a thread of ${forum.name} about the ${kind} side; it waits for the ${waiting.join(' and ')} side`);

  const status = forum.available_tags.filter((t) => STATUS[forum.name].includes(t.name)).map((t) => t.id);
  const applied_tags = [...(thread.applied_tags ?? []).filter((t) => !status.includes(t)), target.id];
  await discord('PATCH', `/channels/${id}`, { applied_tags, archived: true }); // not locked: a reply from the reporter unarchives it
  console.log(`Resolved a thread of ${forum.name}: ${done}`);
}

async function main() {
  if (!token || !guild) return console.log('::notice::No DISCORD_BOT_TOKEN or DISCORD_GUILD_ID: no thread updated');
  if (!/^(v\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?|server-\d+\.\d+\.\d+)$/.test(tag)) {
    console.log('::error::TAG is not vMAJOR.MINOR.PATCH[-suffix] or server-MAJOR.MINOR.PATCH');
    process.exit(1);
  }
  if (tag.includes('-') && kind === 'launcher') return console.log('::notice::A prerelease: no thread updated'); // the launcher updates itself from stable releases only

  // a link is https://discord.com/channels/<guild id>/<thread id>, maybe with a message id after; thread id -> the sides its pull requests changed
  const links = new Map();
  try {
    for (const { body, sides: changed } of await bodies()) {
      for (const [, g, id] of body.matchAll(/https:\/\/discord\.com\/channels\/(\d+)\/(\d+)/g)) {
        if (g !== guild) console.log('Skipped a link: another server');
        else links.set(id, new Set([...(links.get(id) ?? []), ...changed]));
      }
    }
  } catch (e) {
    console.log(`::error::${e.message}`);
    process.exit(1);
  }
  for (const [id, need] of links) if (!need.has(kind)) links.delete(id); // a thread of the other side only: its own run tells it
  if (!links.size) return console.log(`No Discord thread link of a ${kind} change in the range: nothing to do`);

  const me = (await discord('GET', '/users/@me')).id;
  for (const [id, need] of links) {
    try {
      await resolve(id, need, me);
    } catch (e) {
      console.log(`::error::${e.message}`);
      process.exitCode = 1;
    }
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) await main();

