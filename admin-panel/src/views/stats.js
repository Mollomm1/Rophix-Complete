import React, { useState } from "react";
import { api } from "../api";
import { t, num, robux, bytes, dateTime } from "../i18n";
import { PageHead, Box, Cols, Col, Loading, ErrorBox, useLoad, KV, Tabs } from "../components/ui";
import { DailyBars, RankBars } from "../components/chart";
import { typeName, REVIEW } from "../types";

const R = v => robux(v);
const B = v => bytes(v);

// label + formatter per total
const TOTALS = {
	users: { title: "Users", rows: [
		["total", "Accounts"], ["new24h", "New, 24 hours"], ["new7d", "New, 7 days"], ["new30d", "New, 30 days"], ["active7d", "Played a game, 7 days"],
		["premium", "Premium"], ["unclaimed", "Imported, unclaimed"], ["moderated", "Moderated now"], ["deleted", "Deleted"], ["nameChanges", "Username changes"], ["admins", "Admins"]] },
	social: { title: "Social", rows: [
		["friendships", "Friendships"], ["friendRequests", "Pending friend requests"], ["follows", "Follows"], ["blocks", "Blocks"], ["privateMessages", "Private messages"],
		["systemMessages", "System messages"], ["news", "News posts"], ["conversations", "Chat conversations"], ["chatMessages", "Chat messages"], ["chatMessages24h", "Chat messages, 24 hours"],
		["notifications", "Notifications"], ["gameUpdates", "Game updates"]] },
	groups: { title: "Groups", rows: [
		["total", "Groups"], ["memberships", "Memberships"], ["roles", "Roles"], ["wallPosts", "Wall posts"], ["joinRequests", "Pending join requests"], ["allies", "Ally relationships"],
		["locked", "Locked"], ["funds", "Group funds", R]] },
	games: { title: "Games", rows: [
		["universes", "Games"], ["public", "Public"], ["places", "Places"], ["visits", "Visits"], ["plays", "Plays"], ["plays24h", "Plays, 24 hours"], ["playing", "Playing now"],
		["servers", "Running servers"], ["serversAllTime", "Servers started"], ["favorites", "Favorites"], ["upVotes", "Upvotes"], ["downVotes", "Downvotes"],
		["gamePasses", "Game passes"], ["passesSold", "Game passes sold"], ["developerProducts", "Developer products"], ["receipts", "Developer product purchases"],
		["privateServers", "Active private servers"], ["dataStoreEntries", "Data store entries"], ["badges", "Badges"], ["badgeAwards", "Badges awarded"],
		["sponsoredGames", "Sponsored game runs"], ["userAds", "User ads"]] },
	economy: { title: "Economy", rows: [
		["robux", "Rophux held by users", R], ["groupFunds", "Rophux held by groups", R], ["transactions", "Transactions"], ["purchases", "Purchases"],
		["purchaseVolume", "Rophux spent", R], ["purchases24h", "Purchases, 24 hours"], ["salesVolume", "Rophux earned from sales", R], ["adminCredits", "Rophux added by admins", R],
		["adminDebits", "Rophux removed by admins", R], ["trades", "Trades"], ["tradesCompleted", "Completed trades"], ["resaleListings", "Resale listings"],
		["resaleSales", "Resale purchases"], ["resaleVolume", "Resale volume", R], ["bundlePurchases", "Bundle purchases"]] },
	catalog: { title: "Catalog", rows: [
		["items", "Listings"], ["onSale", "On sale"], ["free", "Free"], ["limited", "Limited"], ["featured", "Featured"], ["bundles", "Bundles"], ["itemSales", "Items sold"],
		["favorites", "Favorites"], ["ownedCopies", "Owned copies"], ["outfits", "Outfits"], ["wornItems", "Items being worn"]] },
	content: { title: "Content", rows: [
		["assets", "Assets"], ["localAssets", "Uploaded here"], ["importedAssets", "Imported from Roblox"], ["versions", "Asset versions"], ["storageBytes", "Asset storage", B],
		["pendingReview", "Waiting for review"], ["rejected", "Rejected"], ["uploads24h", "Uploads, 24 hours"], ["renders", "Cached renders"], ["renderBytes", "Render cache size", B],
		["threeDFiles", "3D files"], ["pendingRenders", "Renders in progress"]] },
	moderation: { title: "Moderation", rows: [
		["punishments", "Punishments"], ["active", "Active punishments"], ["pardoned", "Pardoned"], ["punishments7d", "Punishments, 7 days"], ["assetsReviewed", "Assets reviewed"],
		["adminActions", "Admin actions"], ["adminActions24h", "Admin actions, 24 hours"], ["deniedActions", "Denied admin actions"]] },
};

const SERIES = [
	["signups", "Sign-ups"], ["plays", "Plays"], ["uniquePlayers", "Players"], ["purchases", "Purchases"], ["robuxSpent", "Rophux spent", R], ["trades", "Trades"],
	["chatMessages", "Chat messages"], ["privateMessages", "Private messages"], ["friendships", "New friendships"], ["uploads", "Uploads"], ["imports", "Imported assets"],
	["newGames", "New games"], ["newGroups", "New groups"], ["badgeAwards", "Badges awarded"], ["punishments", "Punishments"], ["servers", "Servers started"], ["adminActions", "Admin actions"],
];

const TOP = [
	["gamesByVisits", "Games by visits", "games"], ["gamesByPlays7d", "Games by plays, 7 days", "games"], ["gamesByFavorites", "Games by favorites", "games"],
	["itemsBySales", "Items by sales", "catalog"], ["itemsByOwners", "Items by owners", "assets"], ["richestUsers", "Most Rophux", "users", R], ["mostItems", "Most items", "users"],
	["mostFriends", "Most friends", "users"], ["mostFollowers", "Most followers", "users"], ["topSpenders", "Most Rophux spent", "users", R], ["topEarners", "Most Rophux earned", "users", R],
	["topChatters7d", "Most chat messages, 7 days", "users"], ["topPlayers7d", "Most plays, 7 days", "users"], ["topCreators", "Most uploads", "users"],
	["groupsByMembers", "Groups by members", "groups"], ["groupsByFunds", "Groups by funds", "groups", R], ["badgesByAwards", "Badges by awards", null],
];

const GENDER = { "0": "Unknown", "1": "Unknown", "2": "Male", "3": "Female" };
const AGES = { unknown: "Unknown", under13: "Under 13", "13to17": "13 to 17", "18to24": "18 to 24", "25plus": "25 and over" };
const AVATAR = { "1": "R6", "3": "R15", R6: "R6", R15: "R15" };

const BREAKDOWNS = [
	["assetTypes", "Assets by type", k => typeName(Number(k))], ["catalogTypes", "Listings by type", k => typeName(Number(k))],
	["transactionTypes", "Transactions by type", k => k], ["tradeStatuses", "Trades by status", k => k], ["punishmentTypes", "Punishments by type", k => k],
	["assetReview", "Assets by review state", k => t(REVIEW[k] || String(k))], ["serverKinds", "Servers by kind", k => k], ["gameGenres", "Games by genre", k => k],
	["locales", "Users by language", k => (k === "unset" ? t("Not set") : k)], ["themes", "Users by site theme", k => (k === "unset" ? t("Not set") : k)],
	["genders", "Users by gender", k => t(GENDER[k] || "Unknown")], ["ages", "Users by age", k => t(AGES[k] || k)], ["avatarTypes", "Avatars by rig", k => AVATAR[k] || k],
	["adminActions", "Admin actions, 30 days", k => k],
];

export default function Stats() {
	const [days, setDays] = useState(30);
	const [d, err, reload] = useLoad(() => api("/stats?days=" + days), [days]);
	const [section, setSection] = useState("totals");
	const [series, setSeries] = useState("signups");

	const head = (
		<PageHead crumbs={[{ label: t("General") }, { label: t("Statistics") }]} title={t("Statistics")} sub={d ? t("Updated {when}", { when: dateTime(d.generated) }) : null}>
			<select className="input input-auto" value={days} onChange={e => setDays(Number(e.target.value))} aria-label={t("Period")}>
				{[7, 14, 30, 90, 180, 365].map(n => <option key={n} value={n}>{t("Last {n} days", { n })}</option>)}
			</select>
			<button type="button" className="btn" onClick={reload}>{t("Refresh")}</button>
		</PageHead>
	);
	if (err && !d) return <>{head}<ErrorBox error={err} onRetry={reload} /></>;
	if (!d) return <>{head}<Loading /></>;

	const s = SERIES.find(x => x[0] === series);
	return (
		<>
			{head}
			<Tabs active={section} onChange={setSection} tabs={[
				{ key: "totals", label: t("Totals") }, { key: "activity", label: t("Activity") }, { key: "top", label: t("Top lists") }, { key: "breakdowns", label: t("Breakdowns") },
			]} />
			{section === "totals" && (
				<div className="masonry">
					{Object.keys(TOTALS).map(g => (
						<Box key={g} title={t(TOTALS[g].title)} className="stat-kv">
							<KV rows={TOTALS[g].rows.map(([k, label, f]) => [t(label), <span className="mono">{d.totals[g] && d.totals[g][k] !== null && d.totals[g][k] !== undefined ? (f || num)(d.totals[g][k]) : "-"}</span>])} />
						</Box>
					))}
				</div>
			)}
			{section === "activity" && (
				<>
					<Box title={t(s[1])} right={
						<select className="input input-auto" value={series} onChange={e => setSeries(e.target.value)} aria-label={t("Measure")}>
							{SERIES.map(x => <option key={x[0]} value={x[0]}>{t(x[1])}</option>)}
						</select>}>
						<DailyBars data={d.series[series] || []} format={s[2]} height={220} title={t(s[1])} />
					</Box>
					<div className="masonry">
						{SERIES.filter(x => x[0] !== series).map(x => (
							<Box key={x[0]} title={t(x[1])}><DailyBars data={d.series[x[0]] || []} format={x[2]} height={110} title={t(x[1])} /></Box>
						))}
					</div>
				</>
			)}
			{section === "top" && (
				<div className="masonry">
					{TOP.map(([k, label, link, f]) => (
						<Box key={k} title={t(label)}>
							<RankBars format={f} rows={(d.top[k] || []).map(r => ({ label: r.name || "#" + r.id, value: Number(r.value), href: link ? "#" + link + "/" + r.id : null }))} />
						</Box>
					))}
				</div>
			)}
			{section === "breakdowns" && (
				<div className="masonry">
					{BREAKDOWNS.map(([k, label, name]) => (
						<Box key={k} title={t(label)}>
							<RankBars rows={(d.breakdowns[k] || []).map(r => ({ label: name(String(r.key)), value: Number(r.value) }))} />
						</Box>
					))}
				</div>
			)}
		</>
	);
}
