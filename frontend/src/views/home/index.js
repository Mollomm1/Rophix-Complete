import React, { useEffect, useState } from "react";
import { SortRow } from "../games";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import { subscribe } from "../../utils/realtime";
import Thumb from "../../components/common/thumb";
import Ad from "../../components/common/ad";
import "../../styles/pages/home";
import "../../styles/common/placeslist.css";
import "../../styles/common/peoplelist.css";
import "../../styles/base/abp.css";
import { T } from "../../i18n";
export default function Home() {
    const {
        authenticated,
        user
    } = useAuthStore();

    if (!authenticated || !user) {
        return (
            <div className="content">
                <div className="row home-container">
                    <div className="col-xs-12">
                        <p>{T("Rophix.Home:Label.YouAreNotLoggedIn")}</p>
                    </div>
                </div>
            </div>
        );
    }

    return (
        <div className="content">
            <div
                id="Skyscraper-Abp-Left"
                className="abp abp-container left-abp"
            >
                <Ad
                    slot={2}
                    title="Roblox_MyHome_Left_160x600"
                    name="Roblox_MyHome_Left_160x600"
                    adSlot="Roblox_MyHome_Left_160x600"
                />
            </div>

            <div id="HomeContainer" className="row home-container">
                <div className="col-xs-12 home-header">
                    <a
                        href={`/users/${user.id}/profile`}
                        className="avatar avatar-headshot-lg"
                    >
                        <Thumb
                            kind="headshot"
                            id={user.id}
                            size="150x150"
                            alt={T("Rophix.Home:Label.Avatar")}
                            className="avatar-card-image"
                        />
                    </a>

                    <div className="home-header-content">
                        <h1>
                            {user.premium && (
                                <>
                                    <span className="icon-premium-medium" />
                                    <span className="icon-premium-small" />
                                </>
                            )}

                            <a href={`/users/${user.id}/profile`}>  {user.displayName || user.username}</a>
                        </h1>
                    </div>
                </div>

                <FriendsRow userId={user.id} />

                <div id="places-list-container" className="col-xs-12">
                    <HomeSorts />
                </div>
            </div>

            <div
                id="Skyscraper-Abp-Right"
                className="abp abp-container right-abp"
            >
                <Ad
                    slot={2}
                    title="Roblox_MyHome_Right_160x600"
                    name="Roblox_MyHome_Right_160x600"
                    adSlot="Roblox_MyHome_Right_160x600"
                />
            </div>
        </div>
    );
}

function HomeSorts() {
    const { apiUrl } = useConfigStore();
    const [sorts, setSorts] = useState(null);
    useEffect(() => {
        apiCall(apiUrl("games", "/v1/games/sorts?model.gameSortsContext=HomeSorts"), { method: "GET" })
            .then(r => setSorts(r.sorts || [])).catch(() => setSorts([]));
    }, []);
    if (!sorts) return <div className="places-list" />;
    return (
        <div className="places-list realtime-places-list">
            {sorts.map(s => <SortRow key={s.token} sort={s} home />)}
        </div>
    );
}

const STATUS = { 1: "online", 2: "game", 3: "studio" };
const SHOWN = 9; // one row on the 970px home

function FriendsRow({ userId }) {
    const { apiUrl } = useConfigStore();
    const [friends, setFriends] = useState(null);
    const [presence, setPresence] = useState({});

    useEffect(() => {
        let dead = false;
        apiCall(apiUrl("friends", "/v1/users/" + userId + "/friends"), { method: "GET" }).then(async r => {
            const list = (r.data || []).filter(f => !f.isDeleted);
            const p = list.length
                ? await apiCall(apiUrl("presence", "/v1/presence/users"), { method: "POST", body: JSON.stringify({ userIds: list.map(f => f.id) }) }).catch(() => null)
                : null;
            if (dead) return;
            const map = {};
            ((p && p.userPresences) || []).forEach(x => { map[x.userId] = x; });
            setPresence(map);
            setFriends(list);
        }).catch(() => { if (!dead) setFriends([]); });
        return () => { dead = true; };
    }, [userId]);

    useEffect(() => subscribe("PresenceBulkNotifications", list => {
        setPresence(m => { const n = { ...m }; (Array.isArray(list) ? list : []).forEach(x => { n[x.userId] = x; }); return n; });
    }), []);

    const type = f => (presence[f.id] && presence[f.id].userPresenceType) || 0;
    const sorted = (friends || []).slice().sort((a, b) => type(b) - type(a) || (a.displayName || a.name).localeCompare(b.displayName || b.name));

    return (
        <div id="people-list-container" className="col-xs-12 people-list-container">
            <div className="container-header people-list-header">
                <h3>{T("Feature.PeopleList:Heading.Friends")}{friends && <span className="friends-count">({friends.length})</span>}</h3>
                {friends && friends.length > 0 && <a href={"/users/" + userId + "/friends#!/friends"} className="btn-secondary-xs btn-more see-all-link-icon">{T("CommonUI.Controls:Action.SeeAll")}</a>}
            </div>
            <div className="section-content remove-panel people-list">
                {friends === null && <span className="spinner spinner-default" />}
                {friends && friends.length === 0 && <p className="section-content-off">{T("Rophix.Home:Label.YouDonTHaveAnyFriends")} <a className="text-link" href="/search/users">{T("Rophix.Home:Label.FindFriends")}</a></p>}
                {friends && friends.length > 0 && (
                    <ul className="hlist">
                        {sorted.slice(0, SHOWN).map(f => {
                            const pr = presence[f.id];
                            const status = STATUS[type(f)];
                            return (
                                <li key={f.id} className="list-item friend">
                                    <div className="avatar-container">
                                        <a href={"/users/" + f.id + "/profile"} className="text-link friend-link" title={f.displayName || f.name}>
                                            <div className="avatar avatar-card-fullbody">
                                                <span className="avatar-card-link friend-avatar">
                                                    <Thumb kind="headshot" id={f.id} size="150x150" alt={f.name} className="avatar-card-image" />
                                                </span>
                                                {status && <span className={"avatar-status friend-status icon-" + status} title={pr.lastLocation || ""} />}
                                            </div>
                                            <span className="text-overflow friend-name font-caption-header">{f.displayName || f.name}</span>
                                            {status === "game" && pr.gameId && pr.lastLocation && <div className="text-overflow xsmall text-label place-name" title={pr.lastLocation}>{pr.lastLocation}</div>}
                                        </a>
                                    </div>
                                </li>
                            );
                        })}
                    </ul>
                )}
            </div>
        </div>
    );
}
