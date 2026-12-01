import React, { useEffect, useState } from "react";
import { api, site } from "../api";
import { t, num, dateTime, ago, robux } from "../i18n";
import { PageHead, Box, Form, Row, Check, Thumb, Status, Loading, Empty, ErrorBox, Filters, useLoad, useCan, useAction, Tabs, KV, Mono, TextArea } from "../components/ui";
import { AssetPreview } from "../components/viewer";
import { ASSET_TYPES, typeName, REVIEW } from "../types";

export const reviewKind = s => (s === 2 ? "bad" : s === 1 ? "warn" : "good");
export const ReviewStatus = ({ s }) => <Status kind={reviewKind(s)}>{t(REVIEW[s] || "Approved")}</Status>;

// queue on the left, the selected asset (preview, 3d, textures) and the decision on the right
export default function Review({ q }) {
	const can = useCan();
	const status = q.get("status") || "1";
	const type = q.get("type") || "";
	const [list, err, reload] = useLoad(() => api("/assets?moderationStatus=" + status + "&localOnly=" + (status === "0" ? "true" : "false") + (type ? "&assetTypeId=" + type : "") + "&take=100"), [status, type]);
	const [counts, , reloadCounts] = useLoad(() => api("/moderation/assets/counts"), []);
	const [sel, setSel] = useState(null);
	const [tab, setTab] = useState("queue");
	useEffect(() => { if (list && list.data.length && !list.data.some(a => a.id === sel)) setSel(list.data[0].id); }, [list]);
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v !== null && v !== "") n.set(k, v); else n.delete(k);
		window.location.hash = "review" + (n.toString() ? "?" + n.toString() : "");
	};
	const next = () => {
		const i = list.data.findIndex(a => a.id === sel);
		const rest = list.data.filter(a => a.id !== sel);
		setSel(rest.length ? rest[Math.min(i, rest.length - 1)].id : null);
		reload();
		reloadCounts();
	};

	return (
		<>
			<PageHead crumbs={[{ label: t("Moderation") }, { label: t("Asset review") }]} title={t("Asset review")} />
			<Tabs active={tab} onChange={setTab} tabs={[{ key: "queue", label: t("Queue") }, can("moderation.settings") && { key: "settings", label: t("Review settings") }]} />
			{tab === "settings" ? <ReviewSettings /> : (
				<>
					<Filters>
						<Tabs active={status} onChange={v => nav("status", v)} tabs={[
							{ key: "1", label: t("Pending review"), count: counts ? counts.pending : null },
							{ key: "2", label: t("Rejected"), count: counts ? counts.rejected : null },
							{ key: "0", label: t("Approved uploads") },
						]} />
						<select className="input input-auto" value={type} onChange={e => nav("type", e.target.value)} aria-label={t("Type")}>
							<option value="">{t("All types")}</option>
							{ASSET_TYPES.map(x => <option key={x.id} value={x.id}>{t(x.name)}</option>)}
						</select>
					</Filters>
					{err ? <ErrorBox error={err} onRetry={reload} /> : !list ? <Loading /> : list.data.length === 0 ? <Empty>{status === "1" ? t("Nothing is waiting for review.") : t("Nothing here.")}</Empty> : (
						<div className="split">
							<div className="split-list" role="listbox" aria-label={t("Queue")}>
								{list.data.map(a => (
									<button type="button" key={a.id} role="option" aria-selected={a.id === sel} className={"split-item" + (a.id === sel ? " active" : "")} onClick={() => setSel(a.id)}>
										<Thumb kind="Asset" id={a.id} px={42} />
										<span className="split-item-text">
											<span className="split-item-title">{a.name || t("(unnamed)")}</span>
											<span className="split-item-sub">{typeName(a.assetTypeId)}, {a.creatorName || a.creatorId}, {ago(a.created)}</span>
										</span>
									</button>
								))}
							</div>
							<div className="split-detail">{sel && <ReviewItem key={sel} id={sel} onDecided={next} />}</div>
						</div>
					)}
				</>
			)}
		</>
	);
}

export function ReviewItem({ id, onDecided }) {
	const [d, err, reload] = useLoad(() => api("/assets/" + id), [id]);
	if (err) return <ErrorBox error={err} onRetry={reload} />;
	if (!d) return <Loading />;
	const a = d.asset;
	return (
		<>
			<Box title={a.name || t("(unnamed)")} right={<a href={"#assets/" + a.id}>{t("Open asset")}</a>}>
				<div className="review">
					<AssetPreview asset={a} preview={d.preview} />
					<div className="review-info">
						<KV rows={[
							[t("Asset id"), <Mono>{a.id}</Mono>],
							[t("Type"), typeName(a.assetTypeId)],
							[t("Creator"), a.creatorType === 2 ? <a href={"#groups/" + a.creatorId}>{d.creatorName || a.creatorId}</a> : <a href={"#users/" + a.creatorId}>{d.creatorName || a.creatorId}</a>],
							[t("Uploaded"), dateTime(a.created)],
							[t("Version"), num(a.currentVersion)],
							[t("Review"), <ReviewStatus s={a.moderationStatus} />],
							a.moderatedBy && [t("Reviewed by"), <><a href={"#users/" + a.moderatedBy}>{d.moderatorName || a.moderatedBy}</a> <span className="muted small">{dateTime(a.moderatedAt)}</span></>],
							a.moderationNote && [t("Note"), a.moderationNote],
							d.listing && [t("Listing"), <a href={"#catalog/" + a.id}>{d.listing.isForSale ? t("On sale, {price}", { price: robux(d.listing.priceRobux) }) : t("Off sale")}</a>],
							[t("Owners"), num(d.copies)],
						]} />
					</div>
				</div>
			</Box>
			<Decision asset={a} preview={d.preview} onDone={() => { reload(); onDecided && onDecided(); }} />
		</>
	);
}

export function Decision({ asset, preview, onDone }) {
	const can = useCan();
	const [note, setNote] = useState("");
	const [refs, setRefs] = useState(true);
	const [run, busy] = useAction();
	if (!can("moderation.assets")) return null;
	const hasRefs = preview && preview.references && preview.references.length > 0;
	const decide = status => run(async () => {
		await api("/assets/" + asset.id + "/moderate", { method: "POST", body: { status, note, includeReferences: hasRefs && refs } });
		setNote("");
		onDone();
	}, status === 0 ? t("Approved.") : status === 2 ? t("Rejected.") : t("Sent back to review."));
	return (
		<Box title={t("Decision")}>
			<Form foot={<>
				<button type="button" className="btn btn-primary" disabled={busy} onClick={() => decide(0)}>{t("Approve")}</button>
				<button type="button" className="btn btn-danger" disabled={busy} onClick={() => decide(2)}>{t("Reject")}</button>
				{asset.moderationStatus !== 1 && <button type="button" className="btn" disabled={busy} onClick={() => decide(1)}>{t("Back to review")}</button>}
			</>}>
				<TextArea label={t("Note")} value={note} onChange={setNote} rows={2} />
				{hasRefs && <Row label="">
					<Check checked={refs} onChange={setRefs}>{t("Apply to the images it uses ({ids})", { ids: preview.references.join(", ") })}</Check>
				</Row>}
			</Form>
		</Box>
	);
}

function ReviewSettings() {
	const [s, err, reload] = useLoad(() => api("/moderation/assets/settings"), []);
	const [f, setF] = useState(null);
	const [run, busy] = useAction();
	useEffect(() => { if (s) setF({ reviewUploads: s.reviewUploads, reviewTypes: s.reviewTypes || [] }); }, [s]);
	if (err) return <ErrorBox error={err} onRetry={reload} />;
	if (!f) return <Loading />;
	const toggle = id => setF({ ...f, reviewTypes: f.reviewTypes.includes(id) ? f.reviewTypes.filter(x => x !== id) : f.reviewTypes.concat([id]) });
	return (
		<Box title={t("Review settings")}>
			<Form onSubmit={() => run(async () => { await api("/moderation/assets/settings", { method: "PUT", body: f }); reload(); }, t("Saved."))}
				foot={<button type="submit" className="btn btn-primary" disabled={busy}>{t("Save")}</button>}>
				<Row label={t("Uploads")} hint={t("Held uploads show as in review on the site until approved. Game servers still load them.")}>
					<Check checked={f.reviewUploads} onChange={v => setF({ ...f, reviewUploads: v })}>{t("Hold new uploads for review")}</Check>
				</Row>
				<Row label={t("Types")}>
					<div className="checks checks-grid">
						{ASSET_TYPES.map(x => <Check key={x.id} checked={f.reviewTypes.includes(x.id)} disabled={!f.reviewUploads} onChange={() => toggle(x.id)}>{t(x.name)}</Check>)}
					</div>
				</Row>
			</Form>
		</Box>
	);
}

// --- user ads

export function Ads() {
	const [status, setStatus] = useState("Pending");
	const [d, err, reload] = useLoad(() => api("/ads?status=" + status), [status]);
	const [run, busy] = useAction();
	const count = s => d && d.counts ? (d.counts.find(c => c.status === s) || {}).n || 0 : null;
	return (
		<>
			<PageHead crumbs={[{ label: t("Moderation") }, { label: t("User ads") }]} title={t("User ads")} />
			<Tabs active={status} onChange={setStatus} tabs={[
				{ key: "Pending", label: t("Pending review"), count: count("Pending") },
				{ key: "Approved", label: t("Approved"), count: count("Approved") },
				{ key: "Declined", label: t("Declined"), count: count("Declined") },
			]} />
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("Nothing here.")}</Empty> : (
				<div className="ads">
					{d.data.map(({ ad, creatorName }) => (
						<Box key={ad.id} title={ad.name} right={<span className="muted small">{ad.size}</span>}>
							<div className="ad">
								<div className="ad-image"><img src={"/api/assets/" + ad.imageAssetId + "/content"} alt="" /></div>
								<KV rows={[
									[t("By"), <a href={"#users/" + ad.creatorId}>{creatorName || ad.creatorId}</a>],
									[t("Advertises"), ad.targetType === "Group" ? <a href={"#groups/" + ad.targetId}>{ad.targetName}</a> : ad.targetType === "Game" || ad.targetType === "Place" ? <a href={"#games?q=" + encodeURIComponent(ad.targetName || "")}>{ad.targetName}</a> : ad.targetName],
									[t("Link"), ad.targetUrl ? <a href={ad.targetUrl.startsWith("http") ? ad.targetUrl : site(ad.targetUrl)} target="_blank" rel="noreferrer">{ad.targetUrl}</a> : null],
									[t("Bid"), robux(ad.bid)], [t("Spent"), robux(ad.totalBid)], [t("Impressions"), num(ad.impressions)], [t("Clicks"), num(ad.clicks)],
									[t("Created"), dateTime(ad.created)],
								]} />
							</div>
							<div className="form-foot">
								{status !== "Approved" && <button type="button" className="btn btn-primary" disabled={busy} onClick={() => run(async () => { await api("/ads/" + ad.id + "/moderate", { method: "POST", body: { approve: true } }); reload(); }, t("Approved."))}>{t("Approve")}</button>}
								{status !== "Declined" && <button type="button" className="btn btn-danger" disabled={busy} onClick={() => run(async () => { await api("/ads/" + ad.id + "/moderate", { method: "POST", body: { approve: false } }); reload(); }, t("Declined."))}>{t("Decline")}</button>}
							</div>
						</Box>
					))}
				</div>
			)}
		</>
	);
}
