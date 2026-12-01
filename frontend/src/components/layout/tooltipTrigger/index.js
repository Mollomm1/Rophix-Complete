import React, { useRef } from "react";
import { useTooltip } from "../../../managers/tooltipManager";

export function TooltipTrigger({
    children,
    content,
    placement = "bottom",
    arrow = true,
    enabled = true
}) {
    const { showTooltip, hideTooltip } = useTooltip();

    const ref = useRef(null);

    function handleEnter() {
        if (!enabled) return;
        const rect = ref.current.getBoundingClientRect();

        showTooltip({
            content,
            placement,
            arrow,
            style: {
                position: "fixed",
                top: `${rect.bottom}px`,
                left: `${rect.left - rect.width}px`
            }
        });
    }

    function handleLeave() {
        if (!enabled) return;
        hideTooltip();
    }

    return (
        <span
            ref={ref}
            onMouseEnter={handleEnter}
            onMouseLeave={handleLeave}
        >
            {children}
        </span>
    );
}