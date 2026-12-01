import React from "react";
import Popover from "../popover";
import numericalFormat from "../../../utils/numericalFormat";

import { T } from "../../../i18n";
export default function BuyRobuxPopover({
    open,
    anchorRef,
    robux = 0
}) {
    return (
        <Popover
            open={open}
            anchorRef={anchorRef}
            className="buy-robux-popover"
        >
            <div className="gotham-font">
                <ul
                    id="buy-robux-popover-menu"
                    className="dropdown-menu"
                >
                    <li>
                        <a
                            className="rbx-menu-item"
                            href="/transactions"
                            id="nav-robux-balance"
                        >
                            {numericalFormat.formatFull(robux)} {T("Common.AlertsAndOptions:Label.sRobux")}
                        </a>
                    </li>

                    <li>
                        <a
                            className="rbx-menu-item"
                            href="/upgrades/robux?ctx=navpopover"
                        >
                            {T("CommonUI.Controls:Action.BuyRobux")}
                        </a>
                    </li>
                </ul>
            </div>
        </Popover>
    );
}