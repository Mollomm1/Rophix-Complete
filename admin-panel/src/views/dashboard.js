import React, { useEffect } from "react";
import { api } from "../api";
import { t, num, robux, compactRobux, ago } from "../i18n";
import { PageHead, Box, Cols, Col, Status, Loading, ErrorBox, useLoad, useCan, Notice } from "../components/ui";
import { DailyBars, Figure, Figures } from "../components/chart";

export default function Dashboard() {
	const can = useCan();
	const [d, err, reload] = useLoad(() => api("/dashboard"), []);
	useEffect(() => {
		const id = setInterval(reload, 30000);
		return () => clearInterval(id);
	}, []);

	const head = (
		<PageHead crumbs={[{ label: t("General") }, { label: t("Dashboard") }]} title={t("Dashboard")}>
			<button type="button" className="btn" onClick={reload}>{t("Refresh")}</button>
		</PageHead>
	);
	if (err && !d) return <>{head}<ErrorBox error={err} onRetry={reload} /></>;
	if (!d) return <>{head}<Loading /></>;

	const down = d.services.filter(s => s.healthy === 0);
	const workers = d.arbiter && d.arbiter.workers ? d.arbiter.workers : [];
	const ready = workers.filter(w => w.ready && w.alive).length;

	return (
		<>
			{head}
			{down.length > 0 && <Notice kind="err">{t("Down: {names}", { names: down.map(s => s.name).join(", ") })}</Notice>}
			{(d.pendingAssets > 0 && can("moderation.assets")) && <Notice kind="warn"><a href="#review">{t("Assets waiting for review: {n}", { n: num(d.pendingAssets) })}</a></Notice>}
			{(d.pendingAds > 0 && can("ads.moderate")) && <Notice kind="warn"><a href="#ads">{t("User ads waiting for review: {n}", { n: num(d.pendingAds) })}</a></Notice>}
			{(d.openReports > 0 && can("moderation.reports")) && <Notice kind="warn"><a href="#reports">{t("Abuse reports waiting: {n}", { n: num(d.openReports) })}</a></Notice>}
			<Figures>
				<Figure label={t("Users")} value={num(d.users)} href={can("users.view") ? "#users" : null} sub={t("Today: {n}", { n: num(d.usersToday) })} />
				<Figure label={t("Playing now")} value={num(d.playing)} href={can("servers.view") ? "#servers" : null} sub={t("Servers: {n}", { n: num(d.servers) })} />
				<Figure label={t("Plays, 24 hours")} value={num(d.plays24h)} />
				<Figure label={t("Games")} value={num(d.games)} href={can("games.view") ? "#games" : null} />
				<Figure label={t("Catalog listings")} value={num(d.catalogItems)} href={can("catalog.view") ? "#catalog" : null} />
				<Figure label={t("Groups")} value={num(d.groups)} href={can("groups.view") ? "#groups" : null} />
				<Figure label={t("Rophux in circulation")} value={compactRobux(d.robux)} title={robux(d.robux)} />
				<Figure label={t("Purchases, 24 hours")} value={num(d.purchases24h)} />
				<Figure label={t("Chat messages, 24 hours")} value={num(d.chat24h)} />
				<Figure label={t("Moderated accounts")} value={num(d.moderatedUsers)} href={can("users.view") ? "#punishments?active=1" : null} />
			</Figures>
			<Cols>
				<Col>
					<Box title={t("Sign-ups, last 14 days")}><DailyBars data={d.signups} title={t("Sign-ups")} /></Box>
					<Box title={t("Plays, last 14 days")}><DailyBars data={d.playsSeries} title={t("Plays")} /></Box>
					<Box title={t("Newest users")} flush>
						<table className="grid">
							<tbody>
								{d.recentUsers.map(u => (
									<tr key={u.id}>
										<td className="num mono">{u.id}</td>
										<td><a href={"#users/" + u.id}>{u.username}</a></td>
										<td className="muted small">{ago(u.createdAt)}</td>
									</tr>
								))}
							</tbody>
						</table>
					</Box>
				</Col>
				<Col>
					<Box title={t("Services")} flush right={<span className={down.length ? "text-bad" : "muted"}>{t("{ok} of {all} healthy", { ok: num(d.services.length - down.length), all: num(d.services.length) })}</span>}>
						<table className="grid">
							<thead><tr><th>{t("Service")}</th><th className="num">{t("Instances")}</th><th>{t("Status")}</th></tr></thead>
							<tbody>
								{d.services.map(s => (
									<tr key={s.name} className={s.healthy === 0 ? "row-bad" : ""}>
										<td className="mono">{s.name}</td>
										<td className="num">{s.healthy}/{s.total}</td>
										<td>{s.healthy === 0 ? <Status kind="bad">{t("Down")}</Status> : s.healthy < s.total ? <Status kind="warn">{t("Degraded")}</Status> : <Status kind="good">{t("Healthy")}</Status>}</td>
									</tr>
								))}
							</tbody>
						</table>
					</Box>
					<Box title={t("Render arbiter")}>
						{d.arbiter
							? <Status kind={ready ? "good" : "warn"}>{t("Render workers ready: {ready} of {all}. Open jobs: {jobs}", { ready: num(ready), all: num(workers.length), jobs: num(d.arbiter.jobs) })}</Status>
							: <Status kind="bad">{t("Not reachable")}</Status>}
					</Box>
					{can("audit.view") && (
						<Box title={t("Recent admin actions")} flush right={<a href="#audit">{t("Audit log")}</a>}>
							<table className="grid">
								<tbody>
									{d.recentAudit.map(a => (
										<tr key={a.id} className={a.status >= 400 ? "row-bad" : ""}>
											<td><a href={"#users/" + a.adminId}>{a.adminName}</a></td>
											<td className="mono small">{a.action}</td>
											<td className="small">{a.targetType ? a.targetType + " " + a.targetId : ""}</td>
											<td className="muted small">{ago(a.created)}</td>
										</tr>
									))}
								</tbody>
							</table>
						</Box>
					)}
				</Col>
			</Cols>
		</>
	);
}
