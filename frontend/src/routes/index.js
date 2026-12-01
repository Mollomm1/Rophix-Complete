import React, { lazy } from "react";
import { useAuthStore } from "../stores/AuthStore";
import { Route, Redirect } from "react-router-dom/cjs/react-router-dom";

const BaseWrap = lazy(() => import("../layouts/BaseWrap"));

function afterLogin() {
    try {
        const q = new URLSearchParams(window.location.search).get("ReturnUrl");
        if (q && q.startsWith("/") && !q.startsWith("//")) return q;
    } catch (e) {}
    return "/home";
}

function WrappedRoute({ component: Component, ...props }) {
    return (
        <Route
            {...props}
            render={routeProps => (
                <BaseWrap>
                    <Component {...routeProps} />
                </BaseWrap>
            )}
        />
    );
}

function WrappedLoggedInRoute({ component: Component, ...props }) {
    const { authenticated, loading } = useAuthStore();

    if (loading) return null; // wait for session

    if (!authenticated) {
        return <Redirect to="/login" />;
    }

    return (
        <Route
            {...props}
            render={routeProps => (
                <BaseWrap>
                    <Component {...routeProps} />
                </BaseWrap>
            )}
        />
    );
}

function WrappedLoggedOutRoute({ component: Component, ...props }) {
    const { authenticated, loading } = useAuthStore();

    if (loading) return null; // wait for session

    if (authenticated) {
        return <Redirect to={afterLogin()} />;
    }

    return (
        <Route
            {...props}
            render={routeProps => (
                <BaseWrap>
                    <Component {...routeProps} />
                </BaseWrap>
            )}
        />
    );
}

function LoggedInRoute({ component: Component, ...props }) {
    const { authenticated, loading } = useAuthStore();

    if (loading) return null; // wait for session

    if (!authenticated) {
        return <Redirect to="/login" />;
    }

    return (
        <Route
            {...props}
            render={routeProps => (
                <Component {...routeProps} />
            )}
        />
    );
}

function LoggedOutRoute({ component: Component, ...props }) {
    const { authenticated, loading } = useAuthStore();

    if (loading) return null; // wait for session

    if (authenticated) {
        return <Redirect to={afterLogin()} />;
    }

    return (
        <Route
            {...props}
            render={routeProps => (
                <Component {...routeProps} />
            )}
        />
    );
}

export {
    WrappedRoute, WrappedLoggedInRoute, WrappedLoggedOutRoute,
    LoggedInRoute, LoggedOutRoute
};