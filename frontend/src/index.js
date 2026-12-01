import "core-js/stable";
import "regenerator-runtime/runtime";

import React from "react";
import ReactDOM from "react-dom";
import { loadLocale } from "./i18n";

loadLocale().then(() => import("./app")).then(({ default: App }) => ReactDOM.render(
    <App />,
    document.getElementById("rbx-body")
));
