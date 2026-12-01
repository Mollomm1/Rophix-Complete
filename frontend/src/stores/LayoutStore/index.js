import React, { createContext, useContext, useState } from "react";

const LayoutContext = createContext(null);
export function LayoutStore({ children }) {
    const [layout, setLayout] = useState({
        loginBtnVisible: true
    });

    const setLoginBtnVisible = (v) => {
        setLayout(prev => ({
            ...prev,
            loginBtnVisible: v
        }));
    };

    return (
        <LayoutContext.Provider
            value={{
                loginBtnVisible: layout.loginBtnVisible,
                setLoginBtnVisible
            }}
        >
            {children}
        </LayoutContext.Provider>
    );
}

export function useLayoutStore() {
    return useContext(LayoutContext);
}