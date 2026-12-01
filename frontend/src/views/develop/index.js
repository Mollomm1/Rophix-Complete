import React from "react";
import { Redirect, useLocation } from "react-router-dom";

export default function DevelopRedir() {
    const location = useLocation();

    return (
        <Redirect
            to={{
                pathname: "/create",
                search: location.search,
                hash: location.hash
            }}
        />
    );
}