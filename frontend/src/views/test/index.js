import React from "react";
import "../../styles/pages/profile";
import "../../styles/pages/profile/profileAbout.css";
import "../../styles/pages/profile/profileHeader.css";
import "../../styles/pages/profile/profileAccoutrements.css";
import "../../styles/pages/profile/profileSlideshow.css";
export default function Profile() {
    return (
        <div className="content">
            <div id="Leaderboard-Abp" className="abp leaderboard-abp">
                <iframe
                    name="Roblox_Profile_Top_728x90"
                    allowTransparency="true"
                    frameBorder="0"
                    height="110"
                    scrolling="no"
                    data-src=""
                    src="https://web.archive.org/web/20200607212234if_/https://www.roblox.com/user-sponsorship/1"
                    width="728"
                    data-js-adtype="iframead"
                    data-ad-slot="Roblox_Profile_Top_728x90"
                    data-ruffle-polyfilled=""
                />
            </div>

            <div className="profile-container">
                <div>
                    <div className="section profile-header">
                        <div className="section-content profile-header-content">
                            <div className="profile-header-top">
                                <div className="avatar avatar-headshot-lg card-plain profile-avatar-image">
                                    <span className="avatar-card-link avatar-image-link">
                                        <img
                                            alt="ROBLOX"
                                            className="avatar-card-image profile-avatar-thumb"
                                            src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/4771584bf1471129cf8bdd594462c2d9/150/150/AvatarHeadshot/Png"
                                        />
                                    </span>
                                </div>

                                <div className="header-caption">
                                    <div className="header-names">
                                        <div className="header-title">
                                            <span className="icon-premium-medium"></span>
                                            <span className="icon-premium-small"></span>
                                            <h2 className="profile-name text-overflow">
                                                ROBLOX
                                            </h2>
                                            <h3 className="profile-name text-overflow">
                                                ROBLOX
                                            </h3>
                                        </div>
                                    </div>

                                    <div>
                                        <div className="header-userstatus">
                                            <div className="text header-userstatus-text">
                                                <span
                                                    id="userStatusText"
                                                    title="Welcome to Roblox, the Imagination Platform. Make friends, explore, and play games!"
                                                >
                                                    "Welcome to Roblox, the Imagination Platform. Make friends, explore, and play games!"
                                                </span>
                                            </div>

                                            <div
                                                className="form-horizontal"
                                                id="statusForm"
                                                role="form"
                                            >
                                                <div className="form-group form-has-feedback">
                                                    <textarea
                                                        className="form-control input-field"
                                                        id="txtStatusMessage"
                                                        maxLength="254"
                                                        placeholder="What are you up to?"
                                                    />
                                                    <p className="form-control-label">
                                                        undefined/254
                                                    </p>
                                                </div>

                                                <button className="btn-fixed-width btn-control-xs header-userstatus-share-button">
                                                    Save
                                                </button>

                                                <span
                                                    className="spinner spinner-sm header-userstatus-share-progress"
                                                    id="loadingImage"
                                                    title="Sharing..."
                                                />
                                            </div>
                                        </div>
                                    </div>

                                    <div className="header-details">
                                        <ul className="details-info">
                                            <li>
                                                <div className="text-label font-caption-header">
                                                    Friends
                                                </div>
                                                <a
                                                    className="text-name"
                                                    href="https://web.archive.org/web/20200607212234/https://www.roblox.com/users/1/friends#!/friends"
                                                >
                                                    <span
                                                        className="font-header-2"
                                                        title="0"
                                                    >
                                                        0
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <div className="text-label font-caption-header">
                                                    Followers
                                                </div>
                                                <a
                                                    className="text-name"
                                                    href="https://web.archive.org/web/20200607212234/https://www.roblox.com/users/1/friends#!/followers"
                                                >
                                                    <span
                                                        className="font-header-2"
                                                        title="3,474,776"
                                                    >
                                                        3M+
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <div className="text-label font-caption-header">
                                                    Following
                                                </div>
                                                <a
                                                    className="text-name"
                                                    href="https://web.archive.org/web/20200607212234/https://www.roblox.com/users/1/friends#!/following"
                                                >
                                                    <span
                                                        className="font-header-2"
                                                        title="0"
                                                    >
                                                        0
                                                    </span>
                                                </a>
                                            </li>
                                        </ul>

                                        <ul className="details-actions desktop-action">
                                            <li className="btn-friends">
                                                <button className="btn-control-md disabled">
                                                    Add Friend
                                                </button>
                                            </li>

                                            <li
                                                className="btn-messages"
                                                id="profile-message-btn"
                                            >
                                                <button
                                                    className="btn-control-md"
                                                    disabled
                                                >
                                                    Message
                                                </button>
                                            </li>

                                            <li
                                                className="btn-messages"
                                                id="profile-chat-btn"
                                            >
                                                <button className="btn-control-md">
                                                    Chat
                                                </button>
                                            </li>
                                        </ul>

                                        <ul className="details-actions mobile-action">
                                            <li className="btn-friends">
                                                <a className="action-friend-pending">
                                                    <div className="icon-friend-pending"></div>
                                                    <div className="text-label small">
                                                        Add Friend
                                                    </div>
                                                </a>
                                            </li>

                                            <li
                                                className="btn-messages center-icon"
                                                id="profile-message-icon"
                                            >
                                                <div className="action-message-disabled">
                                                    <div className="icon-send-message-disabled"></div>
                                                    <div className="text-label small">
                                                        Message
                                                    </div>
                                                </div>
                                            </li>
                                        </ul>
                                    </div>
                                </div>

                                <div className="mobile-user-status">
                                    <div className="header-userstatus">
                                        <div className="text header-userstatus-text">
                                            <span
                                                id="userStatusText"
                                                title="Welcome to Roblox, the Imagination Platform. Make friends, explore, and play games!"
                                            >
                                                "Welcome to Roblox, the Imagination Platform. Make friends, explore, and play games!"
                                            </span>
                                        </div>

                                        <div
                                            className="form-horizontal"
                                            id="statusForm"
                                            role="form"
                                        >
                                            <div className="form-group form-has-feedback">
                                                <textarea
                                                    className="form-control input-field"
                                                    id="txtStatusMessage"
                                                    maxLength="254"
                                                    placeholder="What are you up to?"
                                                />
                                                <p className="form-control-label">
                                                    undefined/254
                                                </p>
                                            </div>

                                            <button className="btn-fixed-width btn-control-xs header-userstatus-share-button">
                                                Save
                                            </button>

                                            <span
                                                className="spinner spinner-sm header-userstatus-share-progress"
                                                id="loadingImage"
                                                title="Sharing..."
                                            />
                                        </div>
                                    </div>
                                </div>
                            </div>

                            <p className="text-error header-details-error"></p>

                            <div id="profile-header-more" className="profile-header-more">
                                <a
                                    id="popover-link"
                                    className="rbx-menu-item"
                                    data-toggle="popover"
                                    data-original-title=""
                                    title=""
                                >
                                    <span className="icon-more"></span>
                                </a>

                                <div
                                    id="popover-content"
                                    className="rbx-popover-content"
                                    data-toggle="profile-header-popover-content"
                                >
                                    <ul className="dropdown-menu" role="menu">
                                        <li id="profile-message-in-menu">
                                            <a
                                                tabIndex="0"
                                                role="button"
                                                id="profile-message"
                                            >
                                                Message
                                            </a>
                                        </li>

                                        <li>
                                            <a
                                                tabIndex="0"
                                                role="button"
                                                id="profile-follow-user"
                                            >
                                                Follow
                                            </a>
                                        </li>

                                        <li>
                                            <a
                                                tabIndex="0"
                                                role="button"
                                                id="profile-trade-items"
                                            >
                                                Trade Items
                                            </a>
                                        </li>

                                        <li>
                                            <a
                                                tabIndex="0"
                                                role="button"
                                                id="profile-block-user"
                                            >
                                                Block User
                                            </a>
                                        </li>
                                    </ul>
                                </div>
                            </div>
                        </div>

                        <div className="alert-system-feedback">
                            <div className="alert alert-warning"></div>
                        </div>

                        <div className="rbx-tabs-horizontal">
                            <ul
                                id="horizontal-tabs"
                                className="nav nav-tabs"
                                role="tablist"
                            >
                                <li className="rbx-tab active">
                                    <a
                                        className="rbx-tab-heading"
                                        href="#about"
                                        id="tab-about"
                                    >
                                        <span className="text-lead">
                                            About
                                        </span>
                                        <span className="rbx-tab-subtitle"></span>
                                    </a>
                                </li>

                                <li className="rbx-tab">
                                    <a
                                        className="rbx-tab-heading"
                                        href="#creations"
                                        id="tab-creations"
                                    >
                                        <span className="text-lead">
                                            Creations
                                        </span>
                                        <span className="rbx-tab-subtitle"></span>
                                    </a>
                                </li>
                            </ul>

                            <div className="tab-content rbx-tab-content">
                                <div className="tab-pane active" id="about">
                                    <div className="section profile-about">
                                        <div className="container-header">
                                            <h3>About</h3>
                                        </div>

                                        <div className="section-content remove-panel">
                                            <div className="profile-about-content toggle-target">
                                                <pre
                                                    id="profile-about-text"
                                                    className="text profile-about-text"
                                                >
                                                    <span className="profile-about-content-text linkify">
                                                        Welcome to the Roblox
                                                        profile! This is where
                                                        you can check out the
                                                        newest items in the
                                                        catalog, and get a
                                                        jumpstart on exploring
                                                        and building on our
                                                        Imagination Platform.
                                                        If you want news on
                                                        updates to the Roblox
                                                        platform, or great new
                                                        experiences to play with
                                                        friends, check out{" "}
                                                        <a
                                                            className="text-link"
                                                            href="https://web.archive.org/web/20200607212234mp_/https://blog.roblox.com"
                                                            target="_blank"
                                                            rel="noopener"
                                                        >
                                                            blog.roblox.com
                                                        </a>
                                                        . Please note, this is
                                                        an automated account. If
                                                        you need to reach Roblox
                                                        for any customer service
                                                        needs find help at{" "}
                                                        <a
                                                            className="text-link"
                                                            href="https://web.archive.org/web/20200607212234mp_/https://www.roblox.com/help"
                                                            target="_blank"
                                                            rel="noopener"
                                                        >
                                                            www.roblox.com/help
                                                        </a>
                                                    </span>
                                                </pre>

                                                <span
                                                    className="toggle-content text-link cursor-pointer"
                                                    data-container-id="profile-about-text"
                                                    data-show-label="Read More"
                                                    data-hide-label="Show Less"
                                                    style={{ display: "none" }}
                                                >
                                                    Read More
                                                </span>
                                            </div>

                                            <div id="aliases-container"></div>

                                            <div className="border-top profile-about-footer">
                                                <a
                                                    href="https://web.archive.org/web/20200607212234/https://www.roblox.com/abusereport/UserProfile?id=1&redirectUrl=https%3A%2F%2Fwww.roblox.com%2Fusers%2F1%2Fprofile"
                                                    className="abuse-report-link abuse-report-modal"
                                                >
                                                    <span className="text-error">
                                                        Report Abuse
                                                    </span>
                                                </a>
                                            </div>
                                        </div>
                                    </div>

                                    <div className="section profile-avatar">
                                        <div
                                            id="use-dynamic-thumbnail-lighting"
                                            className="hidden"
                                            data-use-dynamic-thumbnail-lighting="False"
                                        ></div>

                                        <div className="container-header">
                                            <h3>Currently Wearing</h3>
                                        </div>

                                        <div className="col-sm-6 section-content profile-avatar-left">
                                            <div
                                                id="UserAvatar"
                                                className="thumbnail-holder"
                                                style={{
                                                    width: "300px",
                                                    height: "300px"
                                                }}
                                            >
                                                <span className="thumbnail-span">
                                                    <img
                                                        alt="ROBLOX"
                                                        src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/837931be3a05185708662ddf200ea36a/352/352/Avatar/Png"
                                                    />
                                                </span>

                                                <span className="thumbnail-span-original hidden">
                                                    <img
                                                        alt="ROBLOX"
                                                        src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/837931be3a05185708662ddf200ea36a/352/352/Avatar/Png"
                                                    />
                                                </span>

                                                <span
                                                    className="enable-three-dee btn-control btn-control-lg"
                                                    style={{ visibility: "visible" }}
                                                >
                                                    3D
                                                </span>
                                            </div>
                                        </div>

                                        <div className="col-sm-6 section-content profile-avatar-right">
                                            <div className="profile-avatar-mask">
                                                <div className="profile-accoutrements-container">
                                                    <div
                                                        id="accoutrements-slider"
                                                        className="profile-accoutrements-slider"
                                                    >
                                                        <ul className="accoutrement-items-container">
                                                            <li className="accoutrement-item">
                                                                <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/catalog/86500054/Man-Left-Arm">
                                                                    <img
                                                                        title="Man Left Arm"
                                                                        alt="Man Left Arm"
                                                                        className="accoutrement-image"
                                                                        src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/aef041600981cb63945732738aafa89c/100/100/BodyPart_LeftArm/Png"
                                                                    />
                                                                    <div className="asset-restriction-icon">
                                                                        <span className="icon-label icon--label"></span>
                                                                    </div>
                                                                </a>
                                                            </li>

                                                            <li className="accoutrement-item">
                                                                <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/catalog/86500078/Man-Right-Leg">
                                                                    <img
                                                                        title="Man Right Leg"
                                                                        alt="Man Right Leg"
                                                                        className="accoutrement-image"
                                                                        src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/0f115b15c2fa52d3d3d9971356d7a42f/100/100/BodyPart_RightLeg/Png"
                                                                    />
                                                                    <div className="asset-restriction-icon">
                                                                        <span className="icon-label icon--label"></span>
                                                                    </div>
                                                                </a>
                                                            </li>

                                                            <li className="accoutrement-item">
                                                                <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/catalog/86500036/Man-Right-Arm">
                                                                    <img
                                                                        title="Man Right Arm"
                                                                        alt="Man Right Arm"
                                                                        className="accoutrement-image"
                                                                        src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/93b09df193f45a68e577b1264d35c193/100/100/BodyPart_RightArm/Png"
                                                                    />
                                                                    <div className="asset-restriction-icon">
                                                                        <span className="icon-label icon--label"></span>
                                                                    </div>
                                                                </a>
                                                            </li>

                                                            <li className="accoutrement-item">
                                                                <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/catalog/86500008/Man-Torso">
                                                                    <img
                                                                        title="Man Torso"
                                                                        alt="Man Torso"
                                                                        className="accoutrement-image"
                                                                        src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/360d8ff61355a40d407b0a7f70314ab2/100/100/BodyPart_Torso/Png"
                                                                    />
                                                                    <div className="asset-restriction-icon">
                                                                        <span className="icon-label icon--label"></span>
                                                                    </div>
                                                                </a>
                                                            </li>

                                                            <li className="accoutrement-item">
                                                                <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/catalog/86500064/Man-Left-Leg">
                                                                    <img
                                                                        title="Man Left Leg"
                                                                        alt="Man Left Leg"
                                                                        className="accoutrement-image"
                                                                        src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/cde6707e9d4bc87cfe9b12ebf20b394b/100/100/BodyPart_LeftLeg/Png"
                                                                    />
                                                                    <div className="asset-restriction-icon">
                                                                        <span className="icon-label icon--label"></span>
                                                                    </div>
                                                                </a>
                                                            </li>

                                                            <li className="accoutrement-item">
                                                                <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/catalog/358252359/Jeans-with-Red-Kicks">
                                                                    <img
                                                                        title="Jeans with Red Kicks"
                                                                        alt="Jeans with Red Kicks"
                                                                        className="accoutrement-image"
                                                                        src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/343a657c013350653757b1fad6f10afd/100/100/Pants/Png"
                                                                    />
                                                                </a>
                                                            </li>

                                                            <li className="accoutrement-item">
                                                                <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/catalog/607702162/Roblox-Baseball-Cap">
                                                                    <img
                                                                        title="Roblox Baseball Cap"
                                                                        alt="Roblox Baseball Cap"
                                                                        className="accoutrement-image"
                                                                        src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/27775b8531a754d3d69662a16b3e44d8/100/100/Hat/Png"
                                                                    />
                                                                    <div className="asset-restriction-icon">
                                                                        <span className="icon-label icon--label"></span>
                                                                    </div>
                                                                </a>
                                                            </li>

                                                            <li className="accoutrement-item">
                                                                <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/catalog/607785314/ROBLOX-Jacket">
                                                                    <img
                                                                        title="ROBLOX Jacket"
                                                                        alt="ROBLOX Jacket"
                                                                        className="accoutrement-image"
                                                                        src="https://web.archive.org/web/20200607212234im_/https://tr.rbxcdn.com/0a7f2224371b28dbc6ac7c3f444972d1/100/100/Shirt/Png"
                                                                    />
                                                                    <div className="asset-restriction-icon">
                                                                        <span className="icon-label icon--label"></span>
                                                                    </div>
                                                                </a>
                                                            </li>
                                                        </ul>
                                                    </div>

                                                    <div
                                                        id="accoutrements-page"
                                                        className="profile-accoutrements-page-container"
                                                    >
                                                        <span className="profile-accoutrements-page hidden page-active"></span>
                                                        <span className="profile-accoutrements-page hidden"></span>
                                                        <span className="profile-accoutrements-page hidden"></span>
                                                        <span className="profile-accoutrements-page hidden"></span>
                                                        <span className="profile-accoutrements-page hidden"></span>
                                                        <span className="profile-accoutrements-page hidden"></span>
                                                        <span className="profile-accoutrements-page hidden"></span>
                                                        <span className="profile-accoutrements-page hidden"></span>
                                                        <span className="profile-accoutrements-page hidden"></span>
                                                        <span className="profile-accoutrements-page hidden"></span>
                                                    </div>
                                                </div>
                                            </div>
                                        </div>
                                    </div>

                                    <div className="section layer profile-collections">
                                        <div className="container-header">
                                            <h3>Collections</h3>
                                            <div className="collection-btns"></div>
                                        </div>

                                        <div className="section-content remove-panel">
                                            <ul className="hlist collections-list item-list">
                                                <li className="list-item asset-item collections-item">
                                                    <a
                                                        className="collections-link"
                                                        title="Neon North Star Headphones"
                                                        href="https://web.archive.org/web/20200606060232/https://www.roblox.com/catalog/5108420423/Neon-North-Star-Headphones"
                                                    >
                                                        <div className="img-container">
                                                            <img
                                                                className="asset-thumb-container"
                                                                src="https://web.archive.org/web/20200606060232/https://tr.rbxcdn.com/92e534c9f89bd93fe804d7474c8cc9fe/140/140/Hat/Png"
                                                            />
                                                            <div className="asset-restriction-icon">
                                                                <span className="icon-label icon-null-label"></span>
                                                            </div>
                                                        </div>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Neon North Star Headphones
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item asset-item collections-item">
                                                    <a
                                                        className="collections-link"
                                                        title="New Neons Visor"
                                                        href="https://web.archive.org/web/20200606060232/https://www.roblox.com/catalog/5108138013/New-Neons-Visor"
                                                    >
                                                        <div className="img-container">
                                                            <img
                                                                className="asset-thumb-container"
                                                                src="https://web.archive.org/web/20200606060232/https://tr.rbxcdn.com/b5b9aeed9a33d659987b1142af244751/140/140/Hat/Png"
                                                            />
                                                            <div className="asset-restriction-icon">
                                                                <span className="icon-label icon-null-label"></span>
                                                            </div>
                                                        </div>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            New Neons Visor
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item asset-item collections-item">
                                                    <a
                                                        className="collections-link"
                                                        title="Neon Pilot Jasper - Helmet"
                                                        href="https://web.archive.org/web/20200606060232/https://www.roblox.com/catalog/4989921494/Neon-Pilot-Jasper-Helmet"
                                                    >
                                                        <div className="img-container">
                                                            <img
                                                                className="asset-thumb-container"
                                                                src="https://web.archive.org/web/20200606060232/https://tr.rbxcdn.com/35a00ce4a7b5a6315197a4bd27ff511b/140/140/Hat/Png"
                                                            />
                                                            <div className="asset-restriction-icon">
                                                                <span className="icon-label icon-null-label"></span>
                                                            </div>
                                                        </div>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Neon Pilot Jasper - Helmet
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item asset-item collections-item">
                                                    <a
                                                        className="collections-link"
                                                        title="Gnome Gnome - Hat"
                                                        href="https://web.archive.org/web/20200606060232/https://www.roblox.com/catalog/4924609718/Gnome-Gnome-Hat"
                                                    >
                                                        <div className="img-container">
                                                            <img
                                                                className="asset-thumb-container"
                                                                src="https://web.archive.org/web/20200606060232/https://tr.rbxcdn.com/2654e1565766d405b2ded8b70a42f424/140/140/Hat/Png"
                                                            />
                                                            <div className="asset-restriction-icon">
                                                                <span className="icon-label icon-null-label"></span>
                                                            </div>
                                                        </div>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Gnome Gnome - Hat
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item asset-item collections-item">
                                                    <a
                                                        className="collections-link"
                                                        title="Video Pirate"
                                                        href="https://web.archive.org/web/20200606060232/https://www.roblox.com/catalog/4957246060/Video-Pirate"
                                                    >
                                                        <div className="img-container">
                                                            <img
                                                                className="asset-thumb-container"
                                                                src="https://web.archive.org/web/20200606060232/https://tr.rbxcdn.com/d3707f3f15bd2021754774a21bd006d0/140/140/Hat/Png"
                                                            />
                                                            <div className="asset-restriction-icon">
                                                                <span className="icon-label icon-null-label"></span>
                                                            </div>
                                                        </div>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Video Pirate
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item asset-item collections-item">
                                                    <a
                                                        className="collections-link"
                                                        title="Saturn Ring Hat"
                                                        href="https://web.archive.org/web/20200606060232/https://www.roblox.com/catalog/4368724562/Saturn-Ring-Hat"
                                                    >
                                                        <div className="img-container">
                                                            <img
                                                                className="asset-thumb-container icon-placeholder-game"
                                                                src="https://web.archive.org/web/20200606060232/https://tr.rbxcdn.com/c21b7da1caef8ab5aeede8b7b066fb6e/140/140/Hat/Png"
                                                            />
                                                            <div className="asset-restriction-icon">
                                                                <span className="icon-label icon-null-label"></span>
                                                            </div>
                                                        </div>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Saturn Ring Hat
                                                        </span>
                                                    </a>
                                                </li>
                                            </ul>
                                        </div>
                                    </div>

                                    <div className="section">
                                        <div className="container-header">
                                            <h3>Groups</h3>
                                            <div className="container-buttons">
                                                <button
                                                    className="profile-view-selector btn-generic-slideshow-xs btn-secondary-xs"
                                                    title="Slideshow View"
                                                    type="button"
                                                >
                                                    <span className="icon-slideshow selected"></span>
                                                </button>

                                                <button
                                                    className="profile-view-selector btn-generic-grid-xs btn-control-xs"
                                                    title="Grid View"
                                                    type="button"
                                                >
                                                    <span className="icon-grid"></span>
                                                </button>
                                            </div>
                                        </div>

                                        <div className="profile-slide-container section-content remove-panel">
                                            <div
                                                className="switcher slide-switcher groups"
                                                id="groups-switcher"
                                            >
                                                <ul className="slide-items-container switcher-items hlist">
                                                    <li className="switcher-item slide-item-container active">
                                                        <div className="col-sm-6 slide-item-container-left">
                                                            <div className="slide-item-emblem-container">
                                                                <a href="https://web.archive.org/web/20200607212234mp_/https://www.roblox.com/groups/7/Roblox">
                                                                    <img
                                                                        className="slide-item-image"
                                                                        src="https://web.archive.org/web/20200606060233/https://t1.rbxcdn.com/3ea55b7468646f685e8cc65cbf0be9f6"
                                                                    />
                                                                </a>
                                                            </div>
                                                        </div>

                                                        <div className="col-sm-6 text-overflow slide-item-container-right groups">
                                                            <div className="slide-item-info">
                                                                <h2 className="slide-item-name text-overflow groups">
                                                                    Roblox
                                                                </h2>
                                                                <p className="text-description slide-item-description groups">
                                                                    Official fan club of Roblox!
                                                                </p>
                                                            </div>

                                                            <div className="slide-item-stats">
                                                                <ul className="hlist">
                                                                    <li className="list-item">
                                                                        <div className="text-label slide-item-stat-title">
                                                                            Members
                                                                        </div>
                                                                        <div className="text-lead group-members-count">
                                                                            1M+
                                                                        </div>
                                                                    </li>

                                                                    <li className="list-item">
                                                                        <div className="text-label slide-item-stat-title">
                                                                            Rank
                                                                        </div>
                                                                        <div className="text-lead text-overflow group-rank groups">
                                                                            Owner
                                                                        </div>
                                                                    </li>
                                                                </ul>
                                                            </div>
                                                        </div>
                                                    </li>

                                                    <li className="switcher-item slide-item-container">
                                                        <div className="col-sm-6 slide-item-container-left">
                                                            <div className="slide-item-emblem-container">
                                                                <a href="https://web.archive.org/web/20200607212234mp_/https://www.roblox.com/groups/127081/Roblox-Wiki">
                                                                    <img
                                                                        className="slide-item-image"
                                                                        src="https://web.archive.org/web/20200606060233/https://t7.rbxcdn.com/3c30a330116b4303b0cbeda2543bd5f4"
                                                                    />
                                                                </a>
                                                            </div>
                                                        </div>

                                                        <div className="col-sm-6 text-overflow slide-item-container-right groups">
                                                            <div className="slide-item-info">
                                                                <h2 className="slide-item-name text-overflow groups">
                                                                    Roblox Wiki
                                                                </h2>
                                                                <p className="text-description slide-item-description groups">
                                                                    Roblox Wiki: http://wiki.roblox.com/ =================================
                                                                    The official Roblox Wiki group. The purpose of this group is:
                                                                    1) Normal users to give the wiki staff ideas and suggestions.
                                                                    2) The wiki staff to collaborate in a more organized and efficient manner.
                                                                    Wiki applications are always open. The application can be found here:
                                                                    http://polls.roblox.com/roblox-wiki-writer-application
                                                                    Please join if you are a wiki supporter and would like to share your ideas
                                                                    to the people actually who write the wiki.
                                                                </p>
                                                            </div>

                                                            <div className="slide-item-stats">
                                                                <ul className="hlist">
                                                                    <li className="list-item">
                                                                        <div className="text-label slide-item-stat-title">
                                                                            Members
                                                                        </div>
                                                                        <div className="text-lead group-members-count">
                                                                            516K+
                                                                        </div>
                                                                    </li>

                                                                    <li className="list-item">
                                                                        <div className="text-label slide-item-stat-title">
                                                                            Rank
                                                                        </div>
                                                                        <div className="text-lead text-overflow group-rank groups">
                                                                            Wiki System Operator
                                                                        </div>
                                                                    </li>
                                                                </ul>
                                                            </div>
                                                        </div>
                                                    </li>
                                                </ul>

                                                <a className="carousel-control left">
                                                    <span className="icon-carousel-left"></span>
                                                </a>

                                                <a className="carousel-control right">
                                                    <span className="icon-carousel-right"></span>
                                                </a>
                                            </div>
                                        </div>
                                    </div>

                                    <div className="section">
                                        <div className="container-header">
                                            <h3>Roblox Badges</h3>
                                            <a className="btn-min-width btn-secondary-xs btn-more see-more-roblox-badges-button see-all-link">
                                                See More
                                            </a>
                                        </div>

                                        <div className="section-content remove-panel">
                                            <ul className="hlist badge-list">
                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge6"
                                                        className="badge-link"
                                                        title="Homestead"
                                                    >
                                                        <span className="border asset-thumb-container icon-homestead">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Homestead
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge7"
                                                        className="badge-link"
                                                        title="Bricksmith"
                                                    >
                                                        <span className="border asset-thumb-container icon-bricksmith">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Bricksmith
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge3"
                                                        className="badge-link"
                                                        title="Combat Initiation"
                                                    >
                                                        <span className="border asset-thumb-container icon-combat-initiation">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Combat Initiation
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge12"
                                                        className="badge-link"
                                                        title="Veteran"
                                                    >
                                                        <span className="border asset-thumb-container icon-veteran">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Veteran
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge4"
                                                        className="badge-link"
                                                        title="Warrior"
                                                    >
                                                        <span className="border asset-thumb-container icon-warrior">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Warrior
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge2"
                                                        className="badge-link"
                                                        title="Friendship"
                                                    >
                                                        <span className="border asset-thumb-container icon-friendship">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Friendship
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge5"
                                                        className="badge-link"
                                                        title="Bloxxer"
                                                    >
                                                        <span className="border asset-thumb-container icon-bloxxer">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Bloxxer
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge8"
                                                        className="badge-link"
                                                        title="Inviter"
                                                    >
                                                        <span className="border asset-thumb-container icon-inviter">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Inviter
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge1"
                                                        className="badge-link"
                                                        title="Administrator"
                                                    >
                                                        <span className="border asset-thumb-container icon-administrator">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Administrator
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge18"
                                                        className="badge-link"
                                                        title="Welcome To The Club"
                                                    >
                                                        <span className="border asset-thumb-container icon-welcome-to-the-club">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Welcome To The Club
                                                        </span>
                                                    </a>
                                                </li>

                                                <li className="list-item badge-item asset-item rbx-roblox-badge">
                                                    <a
                                                        href="https://web.archive.org/web/20200607212234/https://www.roblox.com/info/roblox-badges#Badge17"
                                                        className="badge-link"
                                                        title="Official Model Maker"
                                                    >
                                                        <span className="border asset-thumb-container icon-official-model-maker">
                                                        </span>
                                                        <span className="font-header-2 text-overflow item-name">
                                                            Official Model Maker
                                                        </span>
                                                    </a>
                                                </li>
                                            </ul>
                                        </div>
                                    </div>

                                    <div className="section"></div>

                                    <div className="section profile-statistics">
                                        <div className="container-header">
                                            <h3>Statistics</h3>
                                        </div>

                                        <div className="section-content">
                                            <ul className="profile-stats-container">
                                                <li className="profile-stat">
                                                    <p className="text-label">
                                                        Join Date
                                                    </p>
                                                    <p className="text-lead">
                                                        2/27/2006
                                                    </p>
                                                </li>

                                                <li className="profile-stat">
                                                    <p className="text-label">
                                                        Place Visits
                                                    </p>
                                                    <p className="text-lead">
                                                        7,158,144
                                                    </p>
                                                </li>
                                            </ul>
                                        </div>
                                    </div>
                                </div>

                                <div className="tab-pane" id="creations">
                                    <div className="profile-game section">
                                        <div className="container-header">
                                            <h3>Games</h3>

                                            <div className="container-buttons">
                                                <button
                                                    className="profile-view-selector btn-generic-slideshow-xs btn-secondary-xs"
                                                    title="Slideshow View"
                                                    type="button"
                                                >
                                                    <span className="icon-slideshow selected"></span>
                                                </button>

                                                <button
                                                    className="profile-view-selector btn-generic-grid-xs btn-control-xs"
                                                    title="Grid View"
                                                    type="button"
                                                >
                                                    <span className="icon-grid"></span>
                                                </button>
                                            </div>
                                        </div>

                                        <div className="game-grid">
                                            <ul className="hlist game-cards">
                                                <li className="list-item game-card game-tile">
                                                    <div className="game-card-container">
                                                        <a
                                                            href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=41324860&Position=1&PageType=Profile"
                                                            className="game-card-link"
                                                        >
                                                            <div className="game-card-thumb-container">
                                                                <img
                                                                    className="game-card-thumb"
                                                                    src="https://web.archive.org/web/20200607212234im_/https://t3.rbxcdn.com/f5f4cb1e3339fb4348c0bbe8c954ac1c"
                                                                    alt="Welcome to ROBLOX Building"
                                                                />
                                                            </div>

                                                            <div
                                                                className="game-card-name game-name-title"
                                                                title="Welcome to ROBLOX Building"
                                                            >
                                                                Welcome to ROBLOX Building
                                                            </div>

                                                            <div className="game-card-info">
                                                                <span className="info-label icon-votes-gray"></span>
                                                                <span className="info-label vote-percentage-label">
                                                                    77%
                                                                </span>
                                                                <span className="info-label no-vote hidden"></span>
                                                                <span className="info-label icon-playing-counts-gray"></span>
                                                                <span
                                                                    className="info-label playing-counts-label"
                                                                    title="0"
                                                                >
                                                                    0
                                                                </span>
                                                            </div>
                                                        </a>
                                                    </div>
                                                </li>

                                                <li className="list-item game-card game-tile">
                                                    <div className="game-card-container">
                                                        <a
                                                            href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=65033&Position=2&PageType=Profile"
                                                            className="game-card-link"
                                                        >
                                                            <div className="game-card-thumb-container">
                                                                <img
                                                                    className="game-card-thumb"
                                                                    src="https://web.archive.org/web/20200607212234im_/https://t2.rbxcdn.com/4536bbe202381824c3c4dcbdc1e987a6"
                                                                    alt="Classic: Happy Home in Robloxia"
                                                                />
                                                            </div>

                                                            <div
                                                                className="game-card-name game-name-title"
                                                                title="Classic: Happy Home in Robloxia"
                                                            >
                                                                Classic: Happy Home in Robloxia
                                                            </div>

                                                            <div className="game-card-info">
                                                                <span className="info-label icon-votes-gray"></span>
                                                                <span className="info-label vote-percentage-label">
                                                                    60%
                                                                </span>
                                                                <span className="info-label no-vote hidden"></span>
                                                                <span className="info-label icon-playing-counts-gray"></span>
                                                                <span
                                                                    className="info-label playing-counts-label"
                                                                    title="0"
                                                                >
                                                                    0
                                                                </span>
                                                            </div>
                                                        </a>
                                                    </div>
                                                </li>

                                                <li className="list-item game-card game-tile">
                                                    <div className="game-card-container">
                                                        <a
                                                            href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=33913&Position=3&PageType=Profile"
                                                            className="game-card-link"
                                                        >
                                                            <div className="game-card-thumb-container">
                                                                <img
                                                                    className="game-card-thumb"
                                                                    src="https://web.archive.org/web/20200607212234im_/https://t5.rbxcdn.com/5134a9ea07f96466ee6237e0fa2cc986"
                                                                    alt="Classic: Glass Houses"
                                                                />
                                                            </div>

                                                            <div
                                                                className="game-card-name game-name-title"
                                                                title="Classic: Glass Houses"
                                                            >
                                                                Classic: Glass Houses
                                                            </div>

                                                            <div className="game-card-info">
                                                                <span className="info-label icon-votes-gray"></span>
                                                                <span className="info-label vote-percentage-label">
                                                                    81%
                                                                </span>
                                                                <span className="info-label no-vote hidden"></span>
                                                                <span className="info-label icon-playing-counts-gray"></span>
                                                                <span
                                                                    className="info-label playing-counts-label"
                                                                    title="0"
                                                                >
                                                                    0
                                                                </span>
                                                            </div>
                                                        </a>
                                                    </div>
                                                </li>

                                                <li className="list-item game-card game-tile">
                                                    <div className="game-card-container">
                                                        <a
                                                            href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=25415&Position=4&PageType=Profile"
                                                            className="game-card-link"
                                                        >
                                                            <div className="game-card-thumb-container">
                                                                <img
                                                                    className="game-card-thumb"
                                                                    src="https://web.archive.org/web/20200607212234im_/https://t0.rbxcdn.com/437f784bf0651c4cc618465d132bca34"
                                                                    alt="Classic: Rocket Arena"
                                                                />
                                                            </div>

                                                            <div
                                                                className="game-card-name game-name-title"
                                                                title="Classic: Rocket Arena"
                                                            >
                                                                Classic: Rocket Arena
                                                            </div>

                                                            <div className="game-card-info">
                                                                <span className="info-label icon-votes-gray"></span>
                                                                <span className="info-label vote-percentage-label">
                                                                    55%
                                                                </span>
                                                                <span className="info-label no-vote hidden"></span>
                                                                <span className="info-label icon-playing-counts-gray"></span>
                                                                <span
                                                                    className="info-label playing-counts-label"
                                                                    title="0"
                                                                >
                                                                    0
                                                                </span>
                                                            </div>
                                                        </a>
                                                    </div>
                                                </li>

                                                <li className="list-item game-card game-tile">
                                                    <div className="game-card-container">
                                                        <a
                                                            href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=45778683&Position=5&PageType=Profile"
                                                            className="game-card-link"
                                                        >
                                                            <div className="game-card-thumb-container">
                                                                <img
                                                                    className="game-card-thumb"
                                                                    src="https://web.archive.org/web/20200607212234im_/https://t5.rbxcdn.com/78aa2e26106efdafacda48670663248f"
                                                                    alt="Classic: Temple of the Ninja Masters!"
                                                                />
                                                            </div>

                                                            <div
                                                                className="game-card-name game-name-title"
                                                                title="Classic: Temple of the Ninja Masters!"
                                                            >
                                                                Classic: Temple of the Ninja Masters!
                                                            </div>

                                                            <div className="game-card-info">
                                                                <span className="info-label icon-votes-gray"></span>
                                                                <span className="info-label vote-percentage-label">
                                                                    49%
                                                                </span>
                                                                <span className="info-label no-vote hidden"></span>
                                                                <span className="info-label icon-playing-counts-gray"></span>
                                                                <span
                                                                    className="info-label playing-counts-label"
                                                                    title="0"
                                                                >
                                                                    0
                                                                </span>
                                                            </div>
                                                        </a>
                                                    </div>
                                                </li>

                                                <li className="list-item game-card game-tile">
                                                    <div className="game-card-container">
                                                        <a
                                                            href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=1818&Position=6&PageType=Profile"
                                                            className="game-card-link"
                                                        >
                                                            <div className="game-card-thumb-container">
                                                                <img
                                                                    className="game-card-thumb"
                                                                    src="https://web.archive.org/web/20200607212234im_/https://t1.rbxcdn.com/5975bad14a4cc76aa8e1bbd4de99c022"
                                                                    alt="Classic: Crossroads"
                                                                />
                                                            </div>

                                                            <div
                                                                className="game-card-name game-name-title"
                                                                title="Classic: Crossroads"
                                                            >
                                                                Classic: Crossroads
                                                            </div>

                                                            <div className="game-card-info">
                                                                <span className="info-label icon-votes-gray"></span>
                                                                <span className="info-label vote-percentage-label">
                                                                    84%
                                                                </span>
                                                                <span className="info-label no-vote hidden"></span>
                                                                <span className="info-label icon-playing-counts-gray"></span>
                                                                <span
                                                                    className="info-label playing-counts-label"
                                                                    title="15"
                                                                >
                                                                    15
                                                                </span>
                                                            </div>
                                                        </a>
                                                    </div>
                                                </li>

                                                <li className="list-item game-card game-tile">
                                                    <div className="game-card-container">
                                                        <a
                                                            href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=14403&Position=7&PageType=Profile"
                                                            className="game-card-link"
                                                        >
                                                            <div className="game-card-thumb-container">
                                                                <img
                                                                    className="game-card-thumb"
                                                                    src="https://web.archive.org/web/20200607212234im_/https://t4.rbxcdn.com/cad32ba2dc058f0884645d9bb26e29cf"
                                                                    alt="Classic: Chaos Canyon"
                                                                />
                                                            </div>

                                                            <div
                                                                className="game-card-name game-name-title"
                                                                title="Classic: Chaos Canyon"
                                                            >
                                                                Classic: Chaos Canyon
                                                            </div>

                                                            <div className="game-card-info">
                                                                <span className="info-label icon-votes-gray"></span>
                                                                <span className="info-label vote-percentage-label">
                                                                    61%
                                                                </span>
                                                                <span className="info-label no-vote hidden"></span>
                                                                <span className="info-label icon-playing-counts-gray"></span>
                                                                <span
                                                                    className="info-label playing-counts-label"
                                                                    title="0"
                                                                >
                                                                    0
                                                                </span>
                                                            </div>
                                                        </a>
                                                    </div>
                                                </li>
                                            </ul>
                                        </div>

                                        <div id="games-switcher" className="switcher slide-switcher games">
                                            <ul className="slide-items-container switcher-items hlist">
                                                <li className="switcher-item slide-item-container active">
                                                    <div className="col-sm-6 slide-item-container-left">
                                                        <div className="slide-item-emblem-container">
                                                            <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=41324860&Position=1&PageType=Profile">
                                                                <img
                                                                    className="slide-item-image"
                                                                    src="https://web.archive.org/web/20200607212234im_/https://t3.rbxcdn.com/f5f4cb1e3339fb4348c0bbe8c954ac1c"
                                                                />
                                                            </a>
                                                        </div>
                                                    </div>

                                                    <div className="col-sm-6 slide-item-container-right games">
                                                        <div className="slide-item-info">
                                                            <h2 className="text-overflow slide-item-name games">
                                                                Welcome to ROBLOX Building
                                                            </h2>
                                                            <p className="text-description para-overflow slide-item-description games">
                                                                What will you build?
                                                            </p>
                                                        </div>

                                                        <div className="slide-item-stats">
                                                            <ul className="hlist">
                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Playing
                                                                    </div>
                                                                    <div className="text-lead slide-item-members-count">
                                                                        0
                                                                    </div>
                                                                </li>

                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Visits
                                                                    </div>
                                                                    <div className="text-lead text-overflow slide-item-my-rank games">
                                                                        23M+
                                                                    </div>
                                                                </li>
                                                            </ul>
                                                        </div>
                                                    </div>
                                                </li>

                                                <li className="switcher-item slide-item-container">
                                                    <div className="col-sm-6 slide-item-container-left">
                                                        <div className="slide-item-emblem-container">
                                                            <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=65033&Position=2&PageType=Profile">
                                                                <img
                                                                    className="slide-item-image"
                                                                    src="https://web.archive.org/web/20200607212234/https://t2.rbxcdn.com/4536bbe202381824c3c4dcbdc1e987a6"
                                                                />
                                                            </a>
                                                        </div>
                                                    </div>

                                                    <div className="col-sm-6 slide-item-container-right games">
                                                        <div className="slide-item-info">
                                                            <h2 className="text-overflow slide-item-name games">
                                                                Classic: Happy Home in Robloxia
                                                            </h2>
                                                            <p className="text-description para-overflow slide-item-description games">
                                                                A nice peaceful level with a starting house and a car. Hop in your car and explore the world! Insert furniture into your house! Start a garden! Add houses for friends! Grow your starting level into a huge city! Spice your game up with some hilarious weapons! A police station! A bank! A mountain lair for a criminal mastermind! Your imagination is the limit! Welcome to ROBLOX!
                                                            </p>
                                                        </div>

                                                        <div className="slide-item-stats">
                                                            <ul className="hlist">
                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Playing
                                                                    </div>
                                                                    <div className="text-lead slide-item-members-count">
                                                                        0
                                                                    </div>
                                                                </li>

                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Visits
                                                                    </div>
                                                                    <div className="text-lead text-overflow slide-item-my-rank games">
                                                                        1M+
                                                                    </div>
                                                                </li>
                                                            </ul>
                                                        </div>
                                                    </div>
                                                </li>

                                                <li className="switcher-item slide-item-container">
                                                    <div className="col-sm-6 slide-item-container-left">
                                                        <div className="slide-item-emblem-container">
                                                            <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=33913&Position=3&PageType=Profile">
                                                                <img
                                                                    className="slide-item-image"
                                                                    src="https://web.archive.org/web/20200607212234/https://t5.rbxcdn.com/5134a9ea07f96466ee6237e0fa2cc986"
                                                                />
                                                            </a>
                                                        </div>
                                                    </div>

                                                    <div className="col-sm-6 slide-item-container-right games">
                                                        <div className="slide-item-info">
                                                            <h2 className="text-overflow slide-item-name games">
                                                                Classic: Glass Houses
                                                            </h2>
                                                            <p className="text-description para-overflow slide-item-description games">
                                                                Battle it out with friends in this classic destructible environment!
                                                            </p>
                                                        </div>

                                                        <div className="slide-item-stats">
                                                            <ul className="hlist">
                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Playing
                                                                    </div>
                                                                    <div className="text-lead slide-item-members-count">
                                                                        0
                                                                    </div>
                                                                </li>

                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Visits
                                                                    </div>
                                                                    <div className="text-lead text-overflow slide-item-my-rank games">
                                                                        566K+
                                                                    </div>
                                                                </li>
                                                            </ul>
                                                        </div>
                                                    </div>
                                                </li>

                                                <li className="switcher-item slide-item-container">
                                                    <div className="col-sm-6 slide-item-container-left">
                                                        <div className="slide-item-emblem-container">
                                                            <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=25415&Position=4&PageType=Profile">
                                                                <img
                                                                    className="slide-item-image"
                                                                    src="https://web.archive.org/web/20200607212234/https://t0.rbxcdn.com/437f784bf0651c4cc618465d132bca34"
                                                                />
                                                            </a>
                                                        </div>
                                                    </div>

                                                    <div className="col-sm-6 slide-item-container-right games">
                                                        <div className="slide-item-info">
                                                            <h2 className="text-overflow slide-item-name games">
                                                                Classic: Rocket Arena
                                                            </h2>
                                                            <p className="text-description para-overflow slide-item-description games">
                                                                This map goes back to the basics: rockets, jetboots, and blowing up bridges. Out-maneuver your foes using your jetboots, cut off their escape by nuking the bridges, and rain doom down upon them using a rapid-fire rocket launcher. But don't fall in the lava - ouch!
                                                            </p>
                                                        </div>

                                                        <div className="slide-item-stats">
                                                            <ul className="hlist">
                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Playing
                                                                    </div>
                                                                    <div className="text-lead slide-item-members-count">
                                                                        0
                                                                    </div>
                                                                </li>

                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Visits
                                                                    </div>
                                                                    <div className="text-lead text-overflow slide-item-my-rank games">
                                                                        1M+
                                                                    </div>
                                                                </li>
                                                            </ul>
                                                        </div>
                                                    </div>
                                                </li>

                                                <li className="switcher-item slide-item-container">
                                                    <div className="col-sm-6 slide-item-container-left">
                                                        <div className="slide-item-emblem-container">
                                                            <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=45778683&Position=5&PageType=Profile">
                                                                <img
                                                                    className="slide-item-image"
                                                                    src="https://web.archive.org/web/20200607212234/https://t5.rbxcdn.com/78aa2e26106efdafacda48670663248f"
                                                                />
                                                            </a>
                                                        </div>
                                                    </div>

                                                    <div className="col-sm-6 slide-item-container-right games">
                                                        <div className="slide-item-info">
                                                            <h2 className="text-overflow slide-item-name games">
                                                                Classic: Temple of the Ninja Masters!
                                                            </h2>
                                                            <p className="text-description para-overflow slide-item-description games">
                                                                Alone at the edge of the world sits a sacred temple, guarded by 4 powerful Ninja Masters, each given control of one of the elements. Many brave and powerful warriors have attempted to plunder the treasures of this temple, but all who have attempted it have failed. Until nao. Can you and your crew of the world's most resourceful pirates stand against the might of the Ninja Masters? Only time will tell.
                                                            </p>
                                                        </div>

                                                        <div className="slide-item-stats">
                                                            <ul className="hlist">
                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Playing
                                                                    </div>
                                                                    <div className="text-lead slide-item-members-count">
                                                                        0
                                                                    </div>
                                                                </li>

                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Visits
                                                                    </div>
                                                                    <div className="text-lead text-overflow slide-item-my-rank games">
                                                                        688K+
                                                                    </div>
                                                                </li>
                                                            </ul>
                                                        </div>
                                                    </div>
                                                </li>

                                                <li className="switcher-item slide-item-container">
                                                    <div className="col-sm-6 slide-item-container-left">
                                                        <div className="slide-item-emblem-container">
                                                            <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=1818&Position=6&PageType=Profile">
                                                                <img
                                                                    className="slide-item-image"
                                                                    src="https://web.archive.org/web/20200607212234/https://t1.rbxcdn.com/5975bad14a4cc76aa8e1bbd4de99c022"
                                                                />
                                                            </a>
                                                        </div>
                                                    </div>

                                                    <div className="col-sm-6 slide-item-container-right games">
                                                        <div className="slide-item-info">
                                                            <h2 className="text-overflow slide-item-name games">
                                                                Classic: Crossroads
                                                            </h2>
                                                            <p className="text-description para-overflow slide-item-description games">
                                                                The classic ROBLOX level is back!
                                                            </p>
                                                        </div>

                                                        <div className="slide-item-stats">
                                                            <ul className="hlist">
                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Playing
                                                                    </div>
                                                                    <div className="text-lead slide-item-members-count">
                                                                        15
                                                                    </div>
                                                                </li>

                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Visits
                                                                    </div>
                                                                    <div className="text-lead text-overflow slide-item-my-rank games">
                                                                        7M+
                                                                    </div>
                                                                </li>
                                                            </ul>
                                                        </div>
                                                    </div>
                                                </li>

                                                <li className="switcher-item slide-item-container">
                                                    <div className="col-sm-6 slide-item-container-left">
                                                        <div className="slide-item-emblem-container">
                                                            <a href="https://web.archive.org/web/20200607212234/https://www.roblox.com/games/refer?PlaceId=14403&Position=7&PageType=Profile">
                                                                <img
                                                                    className="slide-item-image"
                                                                    src="https://web.archive.org/web/20200607212234/https://t4.rbxcdn.com/cad32ba2dc058f0884645d9bb26e29cf"
                                                                />
                                                            </a>
                                                        </div>
                                                    </div>

                                                    <div className="col-sm-6 slide-item-container-right games">
                                                        <div className="slide-item-info">
                                                            <h2 className="text-overflow slide-item-name games">
                                                                Classic: Chaos Canyon
                                                            </h2>
                                                            <p className="text-description para-overflow slide-item-description games">
                                                                Experience Chaos Canyon - Escape from Desolation Valley, explore the ruins on the cliffs, walk on the Sky Bridge and hold the Battle Cube from invaders! This map features models created by the community, including: PilotLuke, tingc222, and Yahoo.
                                                            </p>
                                                        </div>

                                                        <div className="slide-item-stats">
                                                            <ul className="hlist">
                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Playing
                                                                    </div>
                                                                    <div className="text-lead slide-item-members-count">
                                                                        0
                                                                    </div>
                                                                </li>

                                                                <li className="list-item">
                                                                    <div className="text-label slide-item-stat-title">
                                                                        Visits
                                                                    </div>
                                                                    <div className="text-lead text-overflow slide-item-my-rank games">
                                                                        1M+
                                                                    </div>
                                                                </li>
                                                            </ul>
                                                        </div>
                                                    </div>
                                                </li>
                                            </ul>

                                            <a className="carousel-control left">
                                                <span className="icon-carousel-left"></span>
                                            </a>

                                            <a className="carousel-control right">
                                                <span className="icon-carousel-right"></span>
                                            </a>
                                        </div>
                                    </div>

                                    <div className="section"></div>
                                    <div className="section"></div>
                                </div>
                            </div>
                        </div>
                    </div>
                </div>

                <div>
                    <div className="profile-ads-container">
                        <div
                            id="ProfilePageAdDiv1"
                            className="profile-ad"
                        >
                            <iframe
                                name="Roblox_Profile_Left_300x250"
                                allowTransparency="true"
                                frameBorder="0"
                                height="270"
                                scrolling="no"
                                data-src=""
                                src="https://web.archive.org/web/20200607212234if_/https://www.roblox.com/user-sponsorship/3"
                                width="300"
                                data-js-adtype="iframead"
                                data-ad-slot="Roblox_Profile_Left_300x250"
                                data-ruffle-polyfilled=""
                            />
                        </div>

                        <div
                            id="ProfilePageAdDiv2"
                            className="profile-ad"
                        >
                            <iframe
                                name="Roblox_Profile_Right_300x250"
                                allowTransparency="true"
                                frameBorder="0"
                                height="270"
                                scrolling="no"
                                data-src=""
                                src="https://web.archive.org/web/20200607212234if_/https://www.roblox.com/user-sponsorship/3"
                                width="300"
                                data-js-adtype="iframead"
                                data-ad-slot="Roblox_Profile_Right_300x250"
                                data-ruffle-polyfilled=""
                            />
                        </div>
                    </div>
                </div>
            </div>
        </div>
    );
}