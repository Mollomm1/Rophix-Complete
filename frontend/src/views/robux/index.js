import React from "react";
import { Redirect, useLocation } from "react-router-dom";

export default function RobuxRedir() {
    const location = useLocation();

    return (
        <Redirect
            to={{
                pathname: "/upgrades/robux",
                search: location.search,
                hash: location.hash
            }}
        />
    );
}