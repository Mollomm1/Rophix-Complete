// TooltipManager.js
import React, {
    createContext,
    useContext,
    useLayoutEffect,
    useRef,
    useState
} from "react";
import { createPortal } from "react-dom";

const TooltipContext = createContext(null);

export function TooltipProvider({ children }) {
    const [tooltip, setTooltip] = useState(null);

    const showTooltip = (options) => {
        setTooltip({
            ...options,
            visible: true
        });
    };

    const hideTooltip = () => {
        setTooltip(current => {
            if (!current)
                return null;

            return {
                ...current,
                visible: false
            };
        });
    };

    const removeTooltip = () => {
        setTooltip(null);
    };

    return (
        <TooltipContext.Provider
            value={{
                showTooltip,
                hideTooltip,
                removeTooltip
            }}
        >
            {children}

            <TooltipRenderer
                tooltip={tooltip}
                onRemoved={removeTooltip}
            />
        </TooltipContext.Provider>
    );
}

export function useTooltip() {
    return useContext(TooltipContext);
}

function TooltipRenderer({
    tooltip,
    onRemoved
}) {
    const ref = useRef(null);

    if (!tooltip)
        return null;

    return createPortal(
        <div
            ref={ref}
            className={
                `tooltip ${tooltip.placement || "bottom"} ` +
                `fade ${tooltip.visible ? "in" : ""} ` +
                (tooltip.className || "")
            }
            style={tooltip.style}
            onTransitionEnd={(e) => {
                if (
                    !tooltip.visible &&
                    e.propertyName === "opacity"
                ) {
                    onRemoved();
                }
            }}
        >
            {tooltip.arrow && (
                <div className="tooltip-arrow" />
            )}

            <div className="tooltip-inner">
                {tooltip.content}
            </div>
        </div>,
        document.body
    );
}