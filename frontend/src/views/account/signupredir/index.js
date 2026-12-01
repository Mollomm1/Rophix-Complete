import React from "react";

export default function Signupredir() {
    window.location.href =
        `/${window.location.search}${window.location.hash}`;

    return null;
}