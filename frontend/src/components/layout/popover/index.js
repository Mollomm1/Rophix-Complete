import React, {
    useState,
    useRef,
    useEffect,
    useLayoutEffect,
    useCallback
} from "react";
import ReactDOM from "react-dom";

const GAP = 10;
const VIEWPORT_MARGIN = 8;
const ARROW_HALF = 8;

export function Popover({
    open,
    anchorRef,
    onClose,
    children,
    className = "",
    placement = "bottom",
    align = "end",
    offset = GAP,
    arrow = true
}) {
    const popoverRef = useRef(null);

    const [style, setStyle] = useState(null);
    const [arrowStyle, setArrowStyle] = useState(null);
    const [resolvedPlacement, setResolvedPlacement] = useState(
        placement
    );

    const updatePosition = useCallback(() => {
        const anchorEl =
            anchorRef &&
            anchorRef.current;

        const popoverEl =
            popoverRef.current;

        if (!anchorEl || !popoverEl) {
            return;
        }

        const anchor =
            anchorEl.getBoundingClientRect();

        const popover =
            popoverEl.getBoundingClientRect();

        const viewportWidth =
            document.documentElement.clientWidth;

        const viewportHeight =
            document.documentElement.clientHeight;

        const spaceBelow =
            viewportHeight -
            anchor.bottom;

        const spaceAbove =
            anchor.top;

        let finalPlacement =
            placement;

        if (
            placement === "bottom" &&
            spaceBelow <
                popover.height +
                offset &&
            spaceAbove > spaceBelow
        ) {
            finalPlacement = "top";
        } else if (
            placement === "top" &&
            spaceAbove <
                popover.height +
                offset &&
            spaceBelow > spaceAbove
        ) {
            finalPlacement = "bottom";
        }

        const top =
            finalPlacement === "bottom"
                ? anchor.bottom + offset
                : anchor.top -
                  popover.height -
                  offset;

        let left =
            align === "start"
                ? anchor.left
                : anchor.right -
                  popover.width;

        const minLeft =
            VIEWPORT_MARGIN;

        const maxLeft =
            Math.max(
                VIEWPORT_MARGIN,
                viewportWidth -
                    popover.width -
                    VIEWPORT_MARGIN
            );

        left = Math.min(
            Math.max(
                left,
                minLeft
            ),
            maxLeft
        );

        const anchorCenter =
            anchor.left +
            anchor.width / 2;

        let arrowLeft =
            anchorCenter -
            left +
            7;

        arrowLeft = Math.min(
            Math.max(
                arrowLeft,
                ARROW_HALF * 1.5
            ),
            popover.width -
                ARROW_HALF * 1.5
        );

        setResolvedPlacement(
            finalPlacement
        );

        setStyle({
            position: "fixed",
            top: `${top - 8}px`,
            left: `${left}px`,
            display: "block"
        });

        const nextArrowStyle = {
            position: "absolute",
            left: `${arrowLeft}px`,
            transform: "translateX(-50%)",
            width: 0,
            height: 0,
            display: arrow
                ? "block"
                : "none"
        };

        const arrowColor = document.body.classList.contains("dark-theme") ? "#393b3d" : "#fff"; // match the popover body per theme
        if (
            finalPlacement ===
            "bottom"
        ) {
            nextArrowStyle.top =
                `-${ARROW_HALF}px`;

            nextArrowStyle.borderLeft =
                `${ARROW_HALF}px solid transparent`;

            nextArrowStyle.borderRight =
                `${ARROW_HALF}px solid transparent`;

            nextArrowStyle.borderBottom =
                `${ARROW_HALF}px solid ${arrowColor}`;
        } else {
            nextArrowStyle.bottom =
                `-${ARROW_HALF}px`;

            nextArrowStyle.borderLeft =
                `${ARROW_HALF}px solid transparent`;

            nextArrowStyle.borderRight =
                `${ARROW_HALF}px solid transparent`;

            nextArrowStyle.borderTop =
                `${ARROW_HALF}px solid ${arrowColor}`;
        }

        setArrowStyle(
            nextArrowStyle
        );
    }, [
        anchorRef,
        placement,
        align,
        offset,
        arrow
    ]);

    useLayoutEffect(() => {
        if (!open) {
            setStyle(null);
            setArrowStyle(null);
            return;
        }

        updatePosition();
    }, [
        open,
        updatePosition
    ]);

    useEffect(() => {
        if (!open) {
            return;
        }

        const handleReflow = () => {
            updatePosition();
        };

        window.addEventListener(
            "resize",
            handleReflow
        );

        window.addEventListener(
            "scroll",
            handleReflow,
            true
        );

        let resizeObserver = null;

        if (
            typeof ResizeObserver !==
            "undefined"
        ) {
            resizeObserver =
                new ResizeObserver(
                    handleReflow
                );

            if (
                anchorRef &&
                anchorRef.current
            ) {
                resizeObserver.observe(
                    anchorRef.current
                );
            }

            if (
                popoverRef.current
            ) {
                resizeObserver.observe(
                    popoverRef.current
                );
            }
        }

        return () => {
            window.removeEventListener(
                "resize",
                handleReflow
            );

            window.removeEventListener(
                "scroll",
                handleReflow,
                true
            );

            if (
                resizeObserver
            ) {
                resizeObserver.disconnect();
            }
        };
    }, [
        open,
        anchorRef,
        updatePosition
    ]);

    useEffect(() => {
        if (!open) {
            return;
        }

        // mousedown works in IE11
        const handleMouseDown = event => {
            const target =
                event.target;

            if (
                popoverRef.current &&
                popoverRef.current.contains(
                    target
                )
            ) {
                return;
            }

            if (
                anchorRef &&
                anchorRef.current &&
                anchorRef.current.contains(
                    target
                )
            ) {
                return;
            }

            if (onClose) {
                onClose();
            }
        };

        const handleKeyDown = event => {
            if (
                event.key === "Escape" &&
                onClose
            ) {
                onClose();
            }
        };

        document.addEventListener(
            "mousedown",
            handleMouseDown
        );

        document.addEventListener(
            "keydown",
            handleKeyDown
        );

        return () => {
            document.removeEventListener(
                "mousedown",
                handleMouseDown
            );

            document.removeEventListener(
                "keydown",
                handleKeyDown
            );
        };
    }, [
        open,
        anchorRef,
        onClose
    ]);

    useEffect(() => {
        if (!open) {
            return;
        }

        const previouslyFocused =
            document.activeElement;

        let focusable = null;

        if (
            popoverRef.current
        ) {
            focusable =
                popoverRef.current.querySelector(
                    'a[href], button:not([disabled]), textarea, input, select, [tabindex]:not([tabindex="-1"])'
                );
        }

        if (focusable) {
            focusable.focus();
        } else if (
            popoverRef.current
        ) {
            popoverRef.current.focus();
        }

        return () => {
            if (
                previouslyFocused &&
                previouslyFocused.focus
            ) {
                try {
                    previouslyFocused.focus();
                } catch (e) {
                    // ignore old/removed elements
                }
            }
        };
    }, [open]);

    if (!open) {
        return null;
    }

    const defaultStyle = {
        position: "fixed",
        top: "-9999px",
        left: "-9999px",
        display: "block"
    };

    return ReactDOM.createPortal(
        <div
            ref={popoverRef}
            role="dialog"
            aria-modal="false"
            tabIndex={-1}
            data-popover="true"
            className={
                `popover ${resolvedPlacement} ${className}`
            }
            style={
                style ||
                defaultStyle
            }
        >
            <div
                className="arrow"
                style={arrowStyle}
            />

            <div className="popover-content">
                {children}
            </div>
        </div>,
        document.body
    );
}

export default Popover;