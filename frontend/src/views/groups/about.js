import React, { useEffect, useRef, useState } from "react";
import Thumb from "../../components/common/thumb";
import { t, abbreviate, linkify, fullDate, profileUrl, useApi, errText } from "./shared";
import { gameUrl, votePercent } from "../games/shared";
import "../../styles/pages/games";

// socialLinkIconList
function SocialIcons({ links }) {
	if (!links || !links.length) return null;
	return (
		<social-link-icon-list>
			<div id="social-link-icon-list">
				<ul>
					{links.map(l => (
						<li key={l.id}>
							<div id="social-link-icon">
								<a href={l.url} target="_blank" rel="noopener noreferrer" title={l.type}><span className={"social-link-icon " + l.type} /></a>
							</div>
						</li>
					))}
				</ul>
			</div>
		</social-link-icon-list>
	);
}

function SocialCards({ links }) {
	if (!links || !links.length) return null;
	return (
		<social-links-container>
			<div id="social-links-container">
				<div className="stack social-links">
					<div className="container-header"><h3>{t("Heading.SocialLinks")}</h3></div>
					<div className="section-content remove-panel">
						{links.map(l => (
							<social-link-card key={l.id}>
								<div id="social-link-card">
									<div className="col-xs-12 col-md-4 col-sm-6">
										<a className="social-link" href={l.url} target="_blank" rel="noopener noreferrer" title={l.title}>
											<div className="medallion border">
												<div className="contents">
													<span className={"type-img " + l.type} />
													<div className="title-wrapper"><span className="title">{l.title}</span></div>
												</div>
											</div>
										</a>
									</div>
								</div>
							</social-link-card>
						))}
					</div>
				</div>
			</div>
		</social-links-container>
	);
}

function Members({ groupId, roles }) {
	const api = useApi();
	const shown = roles.filter(r => r.rank > 0);
	const [role, setRole] = useState(shown[0] || null);
	const [cursors, setCursors] = useState([""]);
	const [page, setPage] = useState(null);
	const [error, setError] = useState(false);
	const [presence, setPresence] = useState({});
	const [open, setOpen] = useState(false);
	const ref = useRef(null);
	const cursor = cursors[cursors.length - 1];

	useEffect(() => {
		if (!open) return;
		const close = e => { if (ref.current && !ref.current.contains(e.target)) setOpen(false); };
		document.addEventListener("mousedown", close);
		return () => document.removeEventListener("mousedown", close);
	}, [open]);

	useEffect(() => {
		if (!role) return;
		let dead = false;
		setPage(null);
		setError(false);
		api("groups", "/v1/groups/" + groupId + "/roles/" + role.id + "/users?limit=10&sortOrder=Desc" + (cursor ? "&cursor=" + cursor : ""))
			.then(r => {
				if (dead) return;
				setPage(r);
				const ids = (r.data || []).map(u => u.userId);
				if (ids.length) api("presence", "/v1/presence/users", "POST", { userIds: ids })
					.then(p => { if (!dead) setPresence(m => { const n = { ...m }; (p.userPresences || []).forEach(x => { n[x.userId] = x.userPresenceType; }); return n; }); })
					.catch(() => {});
			})
			.catch(() => { if (!dead) { setError(true); setPage({ data: [] }); } });
		return () => { dead = true; };
	}, [groupId, role && role.id, cursor]);

	if (!role) return null;
	const members = (page && page.data) || [];
	const busy = page === null;

	return (
		<div className="section">
			<div className="container-header group-members-list-container-header">
				<h3>{t("Heading.Members")}</h3>
				{members.length > 0 && (cursors.length > 1 || page.nextPageCursor) && (
					<div className="pager-holder">
						<ul className="pager">
							<li className={"pager-prev" + (cursors.length > 1 ? "" : " disabled")}>
								<button type="button" className="pager-btn" disabled={cursors.length < 2} onClick={() => setCursors(c => c.slice(0, -1))}><span className="icon-left" /></button>
							</li>
							<li className="pager-cur"><span>{cursors.length}</span></li>
							<li className={"pager-next" + (page.nextPageCursor ? "" : " disabled")}>
								<button type="button" className="pager-btn" disabled={!page.nextPageCursor} onClick={() => setCursors(c => c.concat([page.nextPageCursor]))}><span className="icon-right" /></button>
							</li>
						</ul>
					</div>
				)}
				<div ref={ref} className={"input-group-btn group-dropdown" + (open ? " open" : "")}>
					<button type="button" className="input-dropdown-btn" onClick={() => setOpen(!open)}>
						<span className="rbx-selection-label" title={role.name}>{role.name}</span>
						<span className="icon-down-16x16" />
					</button>
					<ul className="dropdown-menu" role="menu">
						{shown.map(r => (
							<li key={r.id} id={"role-" + r.id}>
								<a onClick={() => { setOpen(false); setRole(r); setCursors([""]); }}>
									<span className="text-overflow">{r.name}</span>
									{r.memberCount > 0 && <span className="role-member-count"> ({abbreviate(r.memberCount)})</span>}
								</a>
							</li>
						))}
					</ul>
				</div>
			</div>
			{busy && <div className="spinner spinner-default" />}
			{!busy && members.length === 0 && <div className="section-content-off">{t(error ? "Message.BuildGroupRolesListError" : "Label.NoMembersInRole")}</div>}
			{members.length > 0 && (
				<div className="section-content group-members-list">
					<ul className="hlist">
						{members.map(m => (
							<li key={m.userId} id={"member-" + m.userId} className="list-item member">
								<div className="avatar-container">
									<a href={profileUrl(m.userId)}><span className="avatar-card-link-spanner" /></a>
									<div className="avatar avatar-card-fullbody">
										<span className="avatar-card-image thumbnail-2d-container"><Thumb kind="headshot" id={m.userId} size="150x150" alt={m.displayName} /></span>
										<a className="avatar-status">{presence[m.userId] === 1 && <span className="icon-online" />}</a>
										<a className="avatar-status">{presence[m.userId] === 2 && <span className="icon-game" />}</a>
										<a className="avatar-status">{presence[m.userId] === 3 && <span className="icon-studio" />}</a>
									</div>
									<span className="text-overflow font-caption-header member-name" title={m.displayName}>{m.displayName}</span>
								</div>
							</li>
						))}
					</ul>
				</div>
			)}
		</div>
	);
}

function Wall({ ctx, onFlash, onExile }) {
	const api = useApi();
	const { group, membership, me, metadata } = ctx;
	const perms = membership.permissions.groupPostsPermissions;
	const inGroup = membership.userRole.role.rank > 0 && !!me;
	const myRank = group.owner && me && group.owner.userId === me.id ? 255 : membership.userRole.role.rank;
	const canDelete = membership.permissions.groupPostsPermissions.deleteFromWall;
	const canExile = membership.permissions.groupMembershipPermissions.removeMembers;
	const [posts, setPosts] = useState([]);
	const [next, setNext] = useState(null);
	const [busy, setBusy] = useState(true);
	const [failed, setFailed] = useState(false);
	const [text, setText] = useState("");
	const [sending, setSending] = useState(false);
	const [menu, setMenu] = useState(null);
	const loader = useRef(null);

	function load(cursor) {
		setBusy(true);
		api("groups", "/v2/groups/" + group.id + "/wall/posts?limit=10&sortOrder=Desc" + (cursor ? "&cursor=" + cursor : ""))
			.then(r => { setPosts(p => (cursor ? p.concat(r.data || []) : r.data || [])); setNext(r.nextPageCursor || null); setFailed(false); })
			.catch(() => setFailed(true))
			.finally(() => setBusy(false));
	}
	useEffect(() => { if (perms.viewWall) load(null); }, [group.id]);

	useEffect(() => {
		if (!next || busy || !loader.current) return;
		const io = new IntersectionObserver(es => { if (es[0].isIntersecting) load(next); }, { rootMargin: "300px" });
		io.observe(loader.current);
		return () => io.disconnect();
	}, [next, busy]);

	useEffect(() => {
		if (menu == null) return;
		const close = e => { if (!(e.target.closest && e.target.closest(".group-comments .group-menu"))) setMenu(null); };
		document.addEventListener("mousedown", close);
		return () => document.removeEventListener("mousedown", close);
	}, [menu]);

	if (!perms.viewWall) return null;

	async function send() {
		if (!text.trim() || sending) return;
		setSending(true);
		try {
			const p = await api("groups", "/v2/groups/" + group.id + "/wall/posts", "POST", { body: text.trim() });
			setPosts(list => [p].concat(list));
			setText("");
		} catch (e) { onFlash(errText(e, "Message.SendPostError"), "warning"); }
		finally { setSending(false); }
	}

	async function remove(post) {
		setMenu(null);
		try {
			await api("groups", "/v1/groups/" + group.id + "/wall/posts/" + post.id, "DELETE");
			setPosts(list => list.filter(x => x.id !== post.id));
			onFlash(t("Message.DeleteWallPostSuccess"));
		} catch (e) { onFlash(errText(e, "Message.DeleteWallPostError"), "warning"); }
	}

	const posterRank = p => (p.poster.role ? p.poster.role.rank : 0);
	const canPost = inGroup && perms.postToWall;

	return (
		<div className="section">
			<div className="container-header"><h3>{t("Heading.Wall")}</h3></div>
			{(posts.length > 0 || canPost) && (
				<div className="section-content group-wall group-wall-no-margin">
					{canPost && (
						<div className="form-horizontal group-form" role="form">
							<div className="form-group">
								<textarea id="postData" value={text} onChange={e => setText(e.target.value)} disabled={sending}
									className="form-control input-field" maxLength={metadata.groupPostMaxLength} placeholder={t("Label.WallPostPlaceholder")} />
							</div>
							<button id="postButton" className="btn-secondary-md group-form-button" onClick={send} disabled={sending || !text.trim()}>{t("Action.Post")}</button>
						</div>
					)}
					<div className={"group-comments vlist" + (canPost ? "" : " no-top-border")}>
						{posts.map(post => {
							const mine = me && post.poster.user.userId === me.id;
							const del = mine || (inGroup && canDelete && posterRank(post) < myRank);
							const exile = !mine && inGroup && canExile && posterRank(post) > 0 && posterRank(post) < myRank;
							return (
								<div key={post.id} className="comment list-item">
									<div className="list-header avatar avatar-headshot avatar-headshot-sm">
										<a href={profileUrl(post.poster.user.userId)} className="avatar-card-link">
											<span className="avatar-card-image thumbnail-2d-container"><Thumb kind="headshot" id={post.poster.user.userId} size="48x48" alt={post.poster.user.displayName} /></span>
										</a>
									</div>
									<div className="list-body">
										<a href={profileUrl(post.poster.user.userId)} className="text-name">{post.poster.user.displayName}</a>
										<p className="list-content">{linkify(post.body)}</p>
										<div className="text-date-hint">{fullDate(post.created)}</div>
									</div>
									{(del || exile) && (
										<div className="group-menu">
											<a tabIndex="0" className="rbx-menu-item" onClick={() => setMenu(menu === post.id ? null : post.id)}><span className="icon-more" /></a>
											{menu === post.id && (
												<div className="popover bottom fade in" role="tooltip" style={{ display: "block", top: 24, right: -9, left: "auto" }}>
													<div className="arrow" style={{ left: "auto", right: 16 }} />
													<div className="popover-content">
														<ul className="dropdown-menu" role="menu">
															{del && <li id="delete-post" onClick={() => remove(post)}><a>{t("Action.Delete")}</a></li>}
															{exile && <li id="exile-user" onClick={() => { setMenu(null); onExile(post.poster.user, () => load(null)); }}><a>{t("Action.ExileUser")}</a></li>}
														</ul>
													</div>
												</div>
											)}
										</div>
									)}
								</div>
							);
						})}
					</div>
				</div>
			)}
			{!busy && !failed && posts.length === 0 && <div className="section-content-off">{t("Label.NoWallPosts")}</div>}
			{!busy && failed && <div className="section-content-off">{t("Label.WallPostsUnavailable")}</div>}
			{busy && <div className="loading"><span className="spinner spinner-default" /></div>}
			<div ref={loader} />
		</div>
	);
}

function Games({ groupId }) {
	const api = useApi();
	const [games, setGames] = useState(null);
	const [failed, setFailed] = useState(false);
	const [pageNo, setPageNo] = useState(0);
	useEffect(() => {
		let dead = false;
		setGames(null);
		(async () => {
			try {
				const r = await api("games", "/v2/groups/" + groupId + "/gamesV2?accessFilter=Public&limit=100&sortOrder=Desc");
				const rows = (r && r.data) || [];
				const ids = rows.map(g => g.id).join(",");
				const [v, d] = ids ? await Promise.all([
					api("games", "/v1/games/votes?universeIds=" + ids).catch(() => null),
					api("games", "/v1/games?universeIds=" + ids).catch(() => null)
				]) : [null, null];
				const vote = {}, playing = {};
				((v && v.data) || []).forEach(x => { vote[x.id] = votePercent(x.upVotes, x.downVotes); });
				((d && d.data) || []).forEach(x => { playing[x.id] = x.playing || 0; });
				if (!dead) setGames(rows.map(g => ({ ...g, placeId: g.rootPlace && g.rootPlace.id, votePercentage: vote[g.id], playing: playing[g.id] || 0 })));
			} catch (e) {
				if (!dead) { setFailed(true); setGames([]); }
			}
		})();
		return () => { dead = true; };
	}, [groupId]);
	const busy = games === null;
	const pages = games ? Math.ceil(games.length / 6) : 0;
	const shown = games ? games.slice(pageNo * 6, pageNo * 6 + 6) : [];
	return (
		<div className="section">
			<div className="container-header">
				<h3>{t("Heading.Games")}</h3>
				{pages > 1 && (
					<div className="pager-holder">
						<ul className="pager">
							<li className={"pager-prev" + (pageNo > 0 ? "" : " disabled")}>
								<button type="button" className="pager-btn" disabled={pageNo === 0} onClick={() => setPageNo(pageNo - 1)}><span className="icon-left" /></button>
							</li>
							<li className="pager-cur"><span>{pageNo + 1}</span></li>
							<li className={"pager-next" + (pageNo < pages - 1 ? "" : " disabled")}>
								<button type="button" className="pager-btn" disabled={pageNo >= pages - 1} onClick={() => setPageNo(pageNo + 1)}><span className="icon-right" /></button>
							</li>
						</ul>
					</div>
				)}
			</div>
			<div className="group-games">
				{busy && <div className="spinner spinner-default" />}
				{!busy && shown.length === 0 && <div className="section-content-off">{t(failed ? "Message.LoadGroupGamesError" : "Label.NoGames")}</div>}
				{!busy && shown.length > 0 && (
					<ul className="hlist game-cards">
						{shown.map(g => (
							<li key={g.id} className="list-item">
								<div className="game-card game-tile">
									<div className="game-card-container">
										<a href={gameUrl(g.placeId, g.name)} className="game-card-link">
											<span className="game-card-thumb-container">
												<Thumb kind="gameicon" id={g.id} size="150x150" className="game-card-thumb" alt={g.name} />
											</span>
											<div className="game-card-name game-name-title" title={g.name}>{g.name}</div>
											<div className="game-card-info">
												<span className="info-label icon-votes-gray" />
												{g.votePercentage ? <span className="info-label vote-percentage-label">{g.votePercentage}</span> : <span className="info-label no-vote" />}
												<span className="info-label icon-playing-counts-gray" />
												<span className="info-label playing-counts-label" title={g.playing.toLocaleString("en-US")}>{abbreviate(g.playing)}</span>
											</div>
										</a>
									</div>
								</div>
							</li>
						))}
					</ul>
				)}
			</div>
		</div>
	);
}

export default function About({ ctx, onFlash, onExile }) {
	const api = useApi();
	const { group, membership, roles, me } = ctx;
	const funds = membership.areGroupFundsVisible ? ctx.funds : null;
	const [links, setLinks] = useState([]);
	useEffect(() => {
		api("groups", "/v1/groups/" + group.id + "/social-links").then(r => setLinks(r.data || [])).catch(() => setLinks([]));
	}, [group.id]);

	return (
		<div className="tab-content rbx-tab-content col-xs-12">
			{(group.description || funds !== null) && (
				<div className="section">
					<div className="container-header">
						<h3>{t("Heading.Description")}</h3>
						<SocialIcons links={links} />
					</div>
					<div className="section-content">
						<div className="group-description">{linkify(group.description)}</div>
						{funds !== null && (
							<ul className="border-top group-detail-stats">
								<li className="group-detail-stat col-xs-6 col-md-2">
									<p className="text-label font-caption-header">{t("Label.Funds")}</p>
									<p className="text-lead" />
									<h3 title={"R$ " + funds.toLocaleString()} className="icon-text-wrapper">
										<span className="icon-robux-28x28" />
										<span className="text-robux-lg">{abbreviate(funds)}</span>
									</h3>
								</li>
							</ul>
						)}
					</div>
				</div>
			)}
			{membership.areGroupGamesVisible && <Games groupId={group.id} />}
			<div className="clearfix" />
			{roles && <Members groupId={group.id} roles={roles} />}
			{me && <SocialCards links={links} />}
			<Wall ctx={ctx} onFlash={onFlash} onExile={onExile} />
		</div>
	);
}
