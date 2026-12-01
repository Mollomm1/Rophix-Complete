
import React, { useEffect, useState } from "react";
import "../../../styles/pages/info/roblox-badges"
import "../../../styles/base/abp.css"; 

import WelcomeToTheClub from "../../../assets/images/Badges/WelcomeToTheClub.png";
import Veteran from "../../../assets/images/Badges/Veteran.png";
import Ad from "../../../components/common/ad";
import Friendship from "../../../assets/images/Badges/Friendship.png";
import Ambassador from "../../../assets/images/Badges/Ambassador.png";
import Inviter from "../../../assets/images/Badges/Inviter.png";
import Homestead from "../../../assets/images/Badges/Homestead.png";
import Bricksmith from "../../../assets/images/Badges/Bricksmith.png";
import OfficialModelMaker from "../../../assets/images/Badges/OfficialModelMaker.png";
import CombatInitiation from "../../../assets/images/Badges/CombatInitiation.png";
import Warrior from "../../../assets/images/Badges/Warrior.png";
import Bloxxer from "../../../assets/images/Badges/Bloxxer.png";

import { T } from "../../../i18n";
const badges = {
    membership: [
        {
            id: "Badge18",
            title: T("Rophix.Badges:Heading.WelcomeToTheClubBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThisbadgeisawardedtoplayerswhohaveeverbe"),
            image: WelcomeToTheClub,
            alt: T("Rophix.Badges:Label.BadgeWelcomeToTheClub")
        }
    ],

    community: [
        {
            id: "Badge1",
            title: T("Rophix.Badges:Heading.AdministratorBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThisbadgeidentifiesanaccountasbelongingt"),
            icon: "icon-administrator",
            iconTitle: T("Rophix.Badges:Label.BadgeAdministrator")
        },
        {
            id: "Badge12",
            title: T("Rophix.Badges:Heading.VeteranBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThisbadgerecognizesmemberswhohaveplayedR"),
            image: Veteran,
            alt: T("Rophix.Badges:Label.BadgeVeteran")
        },
        {
            id: "Badge2",
            title: T("Rophix.Badges:Heading.FriendshipBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThisbadgeisgiventoplayerswhohaveembraced"),
            image: Friendship,
            alt: T("Rophix.Badges:Label.BadgeFriendship")
        },
        {
            id: "Badge14",
            title: T("Rophix.Badges:Heading.AmbassadorBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThisbadgewasawardedduringtheAmbassadorPr"),
            image: Ambassador,
            alt: T("Rophix.Badges:Label.BadgeAmbassador")
        },
        {
            id: "Badge8",
            title: T("Rophix.Badges:Heading.InviterBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThisbadgewasawardedduringtheInviterProgr"),
            image: Inviter,
            alt: T("Rophix.Badges:Label.BadgeInviter")
        }
    ],

    developer: [
        {
            id: "Badge6",
            title: T("Rophix.Badges:Heading.HomesteadBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThehomesteadbadgeisearnedbyhavingyourper"),
            image: Homestead,
            alt: T("Rophix.Badges:Label.BadgeHomestead")
        },
        {
            id: "Badge7",
            title: T("Rophix.Badges:Heading.BricksmithBadge"),
            description:
                T("Rophix.Badges:Description.BadgeTheBricksmithbadgeisearnedbyhavingapopul"),
            image: Bricksmith,
            alt: T("Rophix.Badges:Label.BadgeBricksmith")
        },
        {
            id: "Badge17",
            title: T("Rophix.Badges:Heading.OfficialModelMakerBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThisbadgeisawardedtoplayerswhosecreation"),
            image: OfficialModelMaker,
            alt: T("Rophix.Badges:Label.BadgeOfficialModelMaker")
        }
    ],

    gamer: [
        {
            id: "Badge3",
            title: T("Rophix.Badges:Heading.CombatInitiationBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThisbadgewasgrantedwhenaplayerscoredvict"),
            image: CombatInitiation,
            alt: T("Rophix.Badges:Label.BadgeCombatInitiation")
        },
        {
            id: "Badge4",
            title: T("Rophix.Badges:Heading.WarriorBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThisbadgewasgrantedwhenaplayerscoredormo"),
            image: Warrior,
            alt: T("Rophix.Badges:Label.BadgeWarrior")
        },
        {
            id: "Badge5",
            title: T("Rophix.Badges:Heading.BloxxerBadge"),
            description:
                T("Rophix.Badges:Description.BadgeThisbadgewasgrantedwhenaplayerscoredatle"),
            image: Bloxxer,
            alt: T("Rophix.Badges:Label.BadgeBloxxer")
        }
    ]
};

function Badge({ badge, selected }) {
    return (
        <li
            id={badge.id}
            className={`divider-bottom stack-row${selected ? " selected" : ""}`}
        >
            <div className="badge-image">
                {badge.icon ? (
                    <span
                        className={badge.icon}
                        title={badge.iconTitle}
                    />
                ) : (
                    <img
                        src={badge.image}
                        alt={badge.alt}
                        width="75"
                        height="75"
                    />
                )}
            </div>

            <div className="badge-description">
                <h3>{badge.title}</h3>
                <p>{badge.description}</p>
            </div>

            <div style={{ clear: "both" }} />
        </li>
    );
}

function BadgeSection({ title, children }) {
    return (
        <div className="stack">
            <h4>{title}</h4>

            <ul className="stack-list">
                {children}
            </ul>
        </div>
    );
}

export default function Badges() {
    const [selectedBadge, setSelectedBadge] = useState(null);

    useEffect(() => {
        const hash = window.location.hash;

        if (!hash) {
            return;
        }

        const id = hash.substring(1);
        const badge = document.getElementById(id);

        if (!badge) {
            return;
        }

        setSelectedBadge(id);

        setTimeout(() => {
            badge.scrollIntoView({
                behavior: "smooth",
                block: "center"
            });
        }, 0);
    }, []);

    return (
        <div className="content">
            <div
                id="Leaderboard-Abp"
                className="abp leaderboard-abp"
            >
                <Ad
                    slot={1}
                    title={T("Rophix.Badges:Label.LeaderboardAdvertisement")}
                    adSlot=""
                />
            </div>

            <div id="badge-container" className="text badge-container">
                <h1>{T("CommonUI.Features:Label.Badges")}</h1>

                <BadgeSection title={T("Rophix.Badges:Label.MembershipBadges")}>
                    {badges.membership.map((badge) => (
                        <Badge
                            key={badge.id}
                            badge={badge}
                            selected={selectedBadge === badge.id}
                        />
                    ))}
                </BadgeSection>

                <BadgeSection title={T("Rophix.Badges:Label.CommunityBadges")}>
                    {badges.community.map((badge) => (
                        <Badge
                            key={badge.id}
                            badge={badge}
                            selected={selectedBadge === badge.id}
                        />
                    ))}
                </BadgeSection>

                <BadgeSection title={T("Rophix.Badges:Label.DeveloperBadges")}>
                    {badges.developer.map((badge) => (
                        <Badge
                            key={badge.id}
                            badge={badge}
                            selected={selectedBadge === badge.id}
                        />
                    ))}
                </BadgeSection>

                <BadgeSection title={T("Rophix.Badges:Label.GamerBadges")}>
                    {badges.gamer.map((badge) => (
                        <Badge
                            key={badge.id}
                            badge={badge}
                            selected={selectedBadge === badge.id}
                        />
                    ))}
                </BadgeSection>
            </div>
        </div>
    );
}