import React, { useState } from "react";
import "../../styles/pages/createCarrousel";
import logo_studio from "../../assets/images/logo_studio.svg";
import makeanything from "../../assets/images/img_MakeAnything_new.svg";
import reachmillionsofplayers from "../../assets/images/img_ReachMillionsofPlayers_new.svg";
import earnseriouscash from "../../assets/images/img_EarnSeriousCash_new.svg";
import { useAuthStore } from "../../stores/AuthStore";

import { T } from "../../i18n";
export default function DevelopSplash() {
    const { authenticated } = useAuthStore();
    const manageUrl = authenticated ? "/develop/creations" : "/login?ReturnUrl=%2Fdevelop%2Fcreations";

    return (
        <div id="DevelopSplashScreen" className="on-desktop">
            <button
                id="scroll-to-top-btn"
                className="scroll-to-top-btn"
                title={T("Rophix.Develop:Label.GoToTop")}
                type="button"
                onClick={() =>
                    window.scrollTo({
                        top: 0,
                        behavior: "smooth"
                    })
                }
            >
                <img
                    src={logo_studio}
                    width="100%"
                    alt=""
                />
            </button>

            <div className="header-container">
                <div className="header-bg-variation" />

                <div className="header-video-container">
                    <iframe
                        name="bg-header-video"
                        className="header-video"
                        src="https://www.youtube.com/embed/ESONLLLwF8A?mute=1&autoplay=1&showinfo=0&controls=0&disablekb=1&loop=1&playlist=ESONLLLwF8A"
                        title={T("Rophix.Develop:Label.RobloxStudio")}
                        frameBorder="0"
                        allowFullScreen
                    />

                    <div className="header-mask" />
                </div>

                <div className="header-foreground-content">
                    <div className="studio-header-variation">
                        <img
                            className="header-title-logo"
                            src={logo_studio}
                            alt={T("Rophix.Develop:Label.RobloxStudio")}
                        />

                        <h1 className="header-title-text">
                            {T("Rophix.Develop:Label.Studio")}
                        </h1>
                    </div>

                    <div className="no-download-btn">
                        <span className="center">
                            {T("Rophix.Develop:Label.RobloxStudioIsAvailableOnWindows")}
                        </span>

                        <div className="platform-icons">
                            <span className="icon-logo-win" />
                            <span className="icon-logo-apple" />
                        </div>
                    </div>

                    <div>
                        <h1 className="header-main-text">
                            {T("Rophix.Develop:Label.MakeAnythingYouCanImagine")}
                        </h1>

                        <div className="clearfix">
                            <p className="header-subtext">
                                {T("Rophix.Develop:Label.WithOurFREEAndImmersiveCreation")}
                            </p>
                        </div>

                        <div className="download-btn">
                            <button
                                id="launch-button-top"
                                className="studio-launch studio-launch-header btn-primary-lg btn-primary-lg-variation"
                                type="button"
                            >
                                {T("Rophix.Develop:Label.StartCreating")}
                            </button>

                            <div>
                                <a
                                    id="dev-page-link"
                                    className="link"
                                    href={manageUrl}
                                >
                                    {T("Rophix.Develop:Label.ManageMyGames")}
                                    <span className="icon-arrow-right-blue" />
                                </a>
                            </div>
                        </div>
                    </div>
                </div>
            </div>

            <div className="body-container">
                <div className="blurbs-container center">
                    <div className="blurb">
                        <img
                            className="get-started blurb-img-variation"
                            src={makeanything}
                            alt={T("Feature.Groups:Action.GetStarted")}
                        />

                        <div className="blurb-text">
                            <h3>{T("Rophix.Develop:Label.MakeAnything")}</h3>

                            <p>
                                {T("Rophix.Develop:Label.RobloxStudioLetsYouCreateAnything")}
                            </p>
                        </div>
                    </div>

                    <div className="blurb">
                        <img
                            className="create-with-friends blurb-img-variation"
                            src={reachmillionsofplayers}
                            alt={T("Rophix.Develop:Label.CreateWithFriends")}
                        />

                        <div className="blurb-text">
                            <h3>{T("Rophix.Develop:Label.ReachMillionsOfPlayers")}</h3>

                            <p>
                                {T("Rophix.Develop:Label.ConnectWithAMassiveAudienceBy")}
                            </p>
                        </div>
                    </div>

                    <div className="blurb">
                        <img
                            className="earn-serious-cash blurb-img-variation"
                            src={earnseriouscash}
                            alt={T("Rophix.Develop:Label.EarnSeriousCash")}
                        />

                        <div className="blurb-text">
                            <h3>{T("Rophix.Develop:Label.EarnSeriousCash")}</h3>

                            <p>
                                {T("Rophix.Develop:Label.CreatorsLikeYouAreGettingPaid")}
                            </p>
                        </div>
                    </div>
                </div>

                <div className="wiki-container">
                    <div className="wiki-content-wrapper center">
                        <div className="wiki-half-container left">
                            <div className="wiki-image" />
                        </div>

                        <div className="wiki-half-container right center">
                            <div className="wiki-text-container">
                                <h2>{T("Rophix.Develop:Label.DeveloperHub")}</h2>

                                <p>
                                    {T("Rophix.Develop:Label.TheDeveloperHubIsYourOne")}
                                </p>

                                <a
                                    id="wiki-link"
                                    className="text-link link"
                                    href="https://developer.roblox.com/"
                                    target="_blank"
                                    rel="noreferrer"
                                >
                                    {T("Rophix.Develop:Label.ContinueToTheDeveloperHub")}
                                    <span className="icon-arrow-right-blue" />
                                </a>
                            </div>
                        </div>
                    </div>
                </div>

                <div className="footer-container">
                    <div className="footer-bg">
                        <div className="footer-content wrapper center">
                            <h4>
                                {T("Rophix.Develop:Label.RobloxStudioIsFREETryIt")}
                            </h4>

                            <div className="download-btn">
                                <button
                                    id="launch-button-bottom"
                                    className="studio-launch studio-launch-footer btn-primary-lg footer-btn-variation"
                                    type="button"
                                >
                                    {T("Rophix.Develop:Label.StartCreating")}
                                </button>
                            </div>

                            <div className="no-download-btn center">
                                <span className="center">
                                    {T("Rophix.Develop:Label.RobloxStudioIsAvailableOnWindows")}
                                </span>
                            </div>

                            <div className="platform-icons">
                                <span className="icon-logo-win" />
                                <span className="icon-logo-apple" />
                            </div>
                        </div>
                    </div>
                </div>
            </div>
        </div>
    );
}