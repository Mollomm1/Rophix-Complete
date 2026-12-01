import React, { Suspense, lazy, useEffect } from "react";
import {
    BrowserRouter,
    Switch,
    Route,
    Redirect,
    useLocation
} from "react-router-dom";

import { AuthStore, useAuthStore, apiCall } from "./stores/AuthStore";
import { useConfigStore } from "./stores/ConfigStore";
import { TooltipProvider } from "./managers/tooltipManager";
import { loadLocale, getLocale, setLocale } from "./i18n";

import AccountSettings from "./views/my/account";
import Stores from "./stores";
import { LoggedOutRoute, LoggedInRoute, WrappedLoggedInRoute, WrappedLoggedOutRoute, WrappedRoute } from "./routes";

const Badges = lazy(() => import("./views/info/roblox-badges"));
const Terms = lazy(() => import("./views/info/legal").then(m => ({ default: m.Terms })));
const Privacy = lazy(() => import("./views/info/legal").then(m => ({ default: m.Privacy })));
const DevelopSplash = lazy(() => import("./views/create"));
const DevelopRedir = lazy(() => import("./views/develop"));
const LegacyDevelop = lazy(() => import("./views/develop/legacy"));
const Configure = lazy(() => import("./views/develop/configure"));
const Games = lazy(() => import("./views/games"));
const GameDetail = lazy(() => import("./views/games/detail"));
const GameRefer = lazy(() => import("./views/games/refer"));
const GamePass = lazy(() => import("./views/games/pass"));
const ConfigurePrivateServer = lazy(() => import("./views/games/privateServerConfigure"));
const ConfigureUniverse = lazy(() => import("./views/develop/universe"));
const ConfigurePlace = lazy(() => import("./views/develop/place"));

const Test = lazy(() => import("./views/test"));

import SiteWarning from "./components/layout/siteWarning";
const BaseWrap = lazy(() => import("./layouts/BaseWrap"));

const Home = lazy(() => import("./views/home"));
const MyAvatar = lazy(() => import("./views/my/avatar"));
const Catalog = lazy(() => import("./views/catalog"));
const CatalogItem = lazy(() => import("./views/catalogItem"));
const Bundle = lazy(() => import("./views/bundle"));
const Profile = lazy(() => import("./views/profile"));
const Inventory = lazy(() => import("./views/inventory"));
const Favorites = lazy(() => import("./views/inventory/favorites"));
const Trades = lazy(() => import("./views/trades"));
const PlayerSearch = lazy(() => import("./views/search/players"));
const GroupSearch = lazy(() => import("./views/search/groups"));
const TradeWindow = lazy(() => import("./views/trades/window"));
const CreateUserAd = lazy(() => import("./views/userAds/create"));
const BadgePage = lazy(() => import("./views/badges"));
const SponsorGame = lazy(() => import("./views/userAds/sponsor"));
const Messages = lazy(() => import("./views/my/messages"));
const Rollercoaster = lazy(() => import("./views/signup"));
const AvatarSignup = lazy(() => import("./views/signup/rollercoasterRedesign"));
const LegacySignup = lazy(() => import("./views/account/signupredir"));

const Robux = lazy(() => import("./views/upgrades/robux"));
const PaymentMethods = lazy(() => import("./views/upgrades/paymentmethods"));
const RobuxRedir = lazy(() => import("./views/robux"));
const Premium = lazy(() => import("./views/premium"));
const Transactions = lazy(() => import("./views/transactions"));
const Feeds = lazy(() => import("./views/feeds"));
const GroupDetails = lazy(() => import("./views/groups"));
const MyGroups = lazy(() => import("./views/groups").then(m => ({ default: m.MyGroups })));
const CreateGroup = lazy(() => import("./views/groups/create"));
const ConfigureGroup = lazy(() => import("./views/groups/configure"));

const Login = lazy(() => import("./views/login"));
const DiscordAccountPicker = lazy(() => import("./views/login/discord"));
const ReportAbuse = lazy(() => import("./views/abusereport"));
const ForgotPasswordOrUsername = lazy(() => import("./views/login/forgot-password-or-username"));

const ConfirmCode = lazy(() => import("./views/crossdevicelogin/ConfirmCode"));

const Redeem = lazy(() => import("./views/redeem"));
const Download = lazy(() => import("./views/download"));
const NotFound = lazy(() => import("./views/errors/404"));
const NotApproved = lazy(() => import("./views/notApproved"));
const Friends = lazy(() => import("./views/friends"));

function LandingPage() {
    const { authenticated, loading } = useAuthStore();
    if (loading) return null; // wait for session
    if (authenticated) {
        return <Redirect to="/home" />;
    }
    const locale = navigator.language.replace("-", "_");
    if (false) {
        return <AvatarSignup />;
    }
    return <Rollercoaster />;
}

function AuthGate({ children }) {
	const { loading, user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	useEffect(() => {
		if (!user) return;
		let picked = null;
		try { picked = window.localStorage.getItem("rophix-locale"); } catch (e) { /* private mode */ }
		if (picked) return;
		apiCall(apiUrl("locale", "/v1/locales/user-locale")).then(r => {
			const code = r && r.supportedLocale && r.supportedLocale.locale;
			if (code && code !== getLocale().code) setLocale(code);
		}).catch(() => {});
	}, [user && user.id]);
	if (loading) return null;
	return children;
}

function ModerationGuard({ children }) {
	const { moderation } = useAuthStore();
	const path = useLocation().pathname.toLowerCase();
	const free = path === "/not-approved" || path.startsWith("/info/") || path === "/support";
	if (moderation && !free) return <Redirect to="/not-approved" />;
	return children;
}

function App() {
    return (
        <Stores>
            <AuthGate>
            <BrowserRouter>
                <SiteWarning />
                <TooltipProvider>
                    <Suspense fallback={<div />}>
                        <ModerationGuard>
                        <Switch>
                            {/* no BaseWrap */}
                            <Route
                                exact
                                path="/"
                                component={LandingPage}
                            />

                            <LoggedOutRoute
                                exact
                                path="/legacySignup"
                                component={Rollercoaster}
                            />

                            {/* BaseWrap */}
                            <WrappedLoggedInRoute
                                exact
                                path="/home"
                                component={Home}
                            />

                            <WrappedRoute
                                exact
                                path="/games"
                                component={Games}
                            />

                            <WrappedRoute
                                exact
                                path="/games/refer"
                                component={GameRefer}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/private-server/configure"
                                component={ConfigurePrivateServer}
                            />

                            <WrappedRoute
                                exact
                                path="/game-pass/:id(\d+)/:name?"
                                component={GamePass}
                            />

                            <WrappedRoute
                                exact
                                path="/games/:placeId(\d+)/:name?"
                                component={GameDetail}
                            />

                            <WrappedRoute
                                exact
                                path="/catalog"
                                component={Catalog}
                            />

                            <WrappedRoute
                                exact
                                path={["/catalog/:id(\\d+)/:name?", "/library/:id(\\d+)/:name?"]}
                                component={CatalogItem}
                            />

                            <WrappedRoute
                                exact
                                path="/bundles/:id(\d+)/:name?"
                                component={Bundle}
                            />

                            <WrappedRoute
                                exact
                                path="/users/:id(\d+)/profile"
                                component={Profile}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/users/friends"
                                component={Friends}
                            />

                            <WrappedRoute
                                exact
                                path="/users/:id(\d+)/friends"
                                component={Friends}
                            />

                            <WrappedRoute
                                exact
                                path="/users/:id(\d+)/inventory"
                                component={Inventory}
                            />

                            <WrappedRoute
                                exact
                                path="/users/:id(\d+)/favorites"
                                component={Favorites}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/trades"
                                component={Trades}
                            />

                            <WrappedRoute
                                exact
                                path="/search/users"
                                component={PlayerSearch}
                            />

                            <WrappedRoute
                                exact
                                path="/search/groups"
                                component={GroupSearch}
                            />

                            <WrappedRoute
                                exact
                                path="/develop/library"
                                component={LegacyDevelop}
                            />

                            <WrappedRoute
                                exact
                                path="/badges/:id(\d+)/:name?"
                                component={BadgePage}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/user-ads/create"
                                component={CreateUserAd}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/sponsored-games/create"
                                component={SponsorGame}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/users/:id(\d+)/trade"
                                component={TradeWindow}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/my/avatar"
                                component={MyAvatar}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/my/messages"
                                component={Messages}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/my/account"
                                component={AccountSettings}
                            />

                            <WrappedRoute
                                exact
                                path="/upgrades/robux"
                                component={Robux}
                            />

                            <WrappedRoute
                                exact
                                path="/upgrades/paymentmethods"
                                component={PaymentMethods}
                            />

                            <WrappedRoute
                                exact
                                path={["/premium/membership", "/premium"]}
                                component={Premium}
                            />

                            <WrappedRoute
                                exact
                                path={["/transactions", "/my/money.aspx"]}
                                component={Transactions}
                            />

                            <WrappedRoute
                                exact
                                path={["/feeds", "/feeds/"]}
                                component={Feeds}
                            />

                            <WrappedRoute
                                exact
                                path={["/groups/:id(\\d+)", "/groups/:id(\\d+)/:name"]}
                                component={GroupDetails}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/groups/create"
                                component={CreateGroup}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/groups/configure"
                                component={ConfigureGroup}
                            />

                            <WrappedRoute
                                exact
                                path={["/my/groups", "/my/groups.aspx"]}
                                component={MyGroups}
                            />

                            <WrappedRoute
                                exact
                                path={["/download", "/download/"]}
                                component={Download}
                            />

                            <WrappedRoute
                                exact
                                path="/info/roblox-badges"
                                component={Badges}
                            />

                            <WrappedRoute
                                exact
                                path="/info/terms"
                                component={Terms}
                            />

                            <WrappedRoute
                                exact
                                path="/info/privacy"
                                component={Privacy}
                            />

                            <WrappedRoute
                                path="/login/forgot-password-or-username"
                                component={ForgotPasswordOrUsername}
                            />

                            <WrappedLoggedOutRoute
                                exact
                                path="/login/discord"
                                component={DiscordAccountPicker}
                            />

                            <WrappedLoggedOutRoute
                                path="/login"
                                component={Login}
                            />

                            <WrappedRoute
                                path="/account/signupredir"
                                component={LegacySignup}
                            />

                            <WrappedRoute
                                path="/robux"
                                component={RobuxRedir}
                            />

                            <WrappedRoute
                                exact
                                path="/develop"
                                component={DevelopRedir}
                            />

                            {/* legacy 2021 build page, linked from "Manage my games" on /create */}
                            <WrappedRoute
                                exact
                                path={["/develop/creations", "/develop/groups", "/develop/groups/:groupId(\\d+)", "/develop/devex", "/develop/premium-payout"]}
                                component={LegacyDevelop}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path={["/catalog/configure", "/library/configure"]}
                                component={Configure}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/universes/configure"
                                component={ConfigureUniverse}
                            />

                            <WrappedLoggedInRoute
                                exact
                                path="/places/:id(\d+)/update"
                                component={ConfigurePlace}
                            />

                            <WrappedRoute
                                exact
                                path="/create"
                                component={DevelopSplash}
                            />

                            <WrappedLoggedInRoute
                                path="/crossdevicelogin/ConfirmCode"
                                component={ConfirmCode}
                            />

                            <WrappedRoute
                                path="/redeem"
                                component={Redeem}
                            />

                            {/* since July 1, 2020 the old Gamecards link goes to Gift Cards */}
                            <Redirect from="/gamecards" to="/giftcards" />

                            <WrappedLoggedInRoute
                                path="/abusereport/:kind"
                                component={ReportAbuse}
                            />

                            <WrappedRoute
                                path="/test"
                                component={Test}
                            />

                            <WrappedRoute
                                exact
                                path="/not-approved"
                                component={NotApproved}
                            />

                            <WrappedRoute
                                path="*"
                                component={NotFound}
                            />
                        </Switch>
                        </ModerationGuard>
                    </Suspense>
                </TooltipProvider>
            </BrowserRouter>
            </AuthGate>
        </Stores>
    );
}

export default App;
