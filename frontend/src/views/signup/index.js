import "../../styles/pages/rollercoaster";
import "../../styles/base/footer.css";
import "../../styles/global.css";
import React, { useEffect, useRef, useState } from "react";
import RollercoasterFooter from "../../components/layout/rollercoasterFooter";
import { signupYears, ageOn, MIN_SIGNUP_AGE } from "./age";
import { useAuthStore } from "../../stores/AuthStore";

import { T } from "../../i18n";
import { takeDiscordError } from "../login/discordError";
export default function Signup() {
	const auth = useAuthStore();
	const [birthday, setBirthday] = useState({ month: "", day: "", year: "" });

	const [username, setUsername] = useState("");
	const [password, setPassword] = useState("");
	const [gender, setGender] = useState(null);
	const [showPassword, setShowPassword] = useState(false);
	const [submitting, setSubmitting] = useState(false);
	const [formError, setFormError] = useState(takeDiscordError);
	const [usernameError, setUsernameError] = useState("");
	const [passwordError, setPasswordError] = useState("");
	const [birthdayError, setBirthdayError] = useState("");
	const [validated, setValidated] = useState(false);
	const [touched, setTouched] = useState({});
	const lastEdit = useRef(0);
	const formRef = useRef(null);
	const serverSeq = useRef(0);
	const serverKey = useRef("");
	const pwSeq = useRef(0);
	const pwKey = useRef("");
	formRef.current = { username, password, birthday, touched };

	const monthNum = { Jan: "01", Feb: "02", Mar: "03", Apr: "04", May: "05", Jun: "06", Jul: "07", Aug: "08", Sep: "09", Oct: "10", Nov: "11", Dec: "12" };
	const weakPasswords = ["roblox123", "password", "password1", "password12", "password123", "trustno1", "iloveyou", "princess", "abcd1234", "qwertyui", "qwerty", "football", "baseball", "michael", "jennifer", "michelle", "babygirl", "superman", "12345678", "123456789", "1234567890", "123123123", "69696969", "11111111", "22222222", "33333333", "44444444", "55555555", "66666666", "77777777", "88888888", "99999999", "00000000"];

	function getUsernameError(name) {
		var v = name || "";
		if (v.length < 3 || v.length > 20) return T("Authentication.SignUp:Response.UsernameInvalidLength");
		if (v[0] === "_" || v[v.length - 1] === "_") return T("Authentication.SignUp:Response.UsernameInvalidUnderscore");
		if (v.split("_").length > 2) return T("Authentication.SignUp:Response.UsernameTooManyUnderscores");
		if (!/^[a-zA-Z0-9_]*$/.test(v)) return T("Authentication.SignUp:Response.UsernameAllowedCharactersError");
		return "";
	}

	function getPasswordError(pw, name) {
		if (!pw || pw.length < 8) return T("Authentication.SignUp:Response.PasswordWrongShort");
		if (pw === name) return T("Authentication.SignUp:Response.PasswordContainsUsernameError"); // same check
		var low = pw.toLowerCase();
		if (/^[\s]*$/.test(pw)) return T("Feature.AccountSecurityPrompt:Message.Error.PasswordValidation.DumbStrings");
		for (var i = 0; i < weakPasswords.length; i++) if (low === weakPasswords[i]) return T("Feature.AccountSecurityPrompt:Message.Error.PasswordValidation.DumbStrings");
		return "";
	}

	function getBirthdayError(b) {
		if (!b.month || !b.day || !b.year) return T("Authentication.SignUp:Response.BirthdayMustBeSetFirst");
		var m = parseInt(monthNum[b.month] || b.month, 10), d = parseInt(b.day, 10), y = parseInt(b.year, 10);
		if (!(m >= 1 && m <= 12 && d >= 1 && y >= 1)) return T("Authentication.SignUp:Response.InvalidBirthday");
		if (d > new Date(y, m, 0).getDate()) return T("Authentication.SignUp:Response.InvalidBirthday"); // bad day
		if (ageOn(y, m, d, new Date()) < MIN_SIGNUP_AGE) return T("Rophix.Signup:Response.MustBe13");
		return "";
	}

	function fieldState(err, filled, seen) {
		if (err) return "has-error";
		if (filled && seen) return "has-success"; // flip on fix
		return "";
	}

	function touch(field) {
		lastEdit.current = Date.now();
		setTouched(prev => (prev[field] ? prev : { ...prev, [field]: true }));
	}

	function birthdayIso(b) {
		return b.year + "-" + (monthNum[b.month] || b.month) + "-" + b.day + "T00:00:00.000Z";
	}

	useEffect(() => {
		const id = setInterval(() => {
			if (Date.now() - lastEdit.current < 500) return; // edits in flight
			const f = formRef.current;
			if (!f) return;
			const uname = f.username || "";
			if (!uname || getUsernameError(f.username) || getBirthdayError(f.birthday)) return; // client first
			const iso = birthdayIso(f.birthday);
			const key = uname + "|" + iso;
			if (serverKey.current === key) return; // already asked
			serverKey.current = key;
			const seq = ++serverSeq.current;
			auth.validateUsername(uname, iso).then(r => {
				if (serverSeq.current !== seq) return; // stale
				if (r && r.code !== 0 && r.code !== "ValidUsername") setUsernameError(r.message || T("Authentication.SignUp:Response.UsernameNotAvailable"));
			}).catch(() => {});

			const pw = f.password || "";
			if (pw && !getPasswordError(pw, uname)) {
				const pkey = uname + "|" + pw;
				if (pwKey.current !== pkey) {
					pwKey.current = pkey;
					const pseq = ++pwSeq.current;
					auth.validatePassword(uname, pw).then(pr => {
						if (pwSeq.current !== pseq) return; // stale
						if (pr && pr.code !== 0 && pr.code !== "ValidPassword") setPasswordError(pr.message || T("Feature.AccountSecurityPrompt:Message.Error.PasswordValidation.DumbStrings"));
					}).catch(() => {});
				}
			}
		}, 500); // server tick
		return () => clearInterval(id);
	}, []);

    const months = [
        ["Jan", "January"],
        ["Feb", "February"],
        ["Mar", "March"],
        ["Apr", "April"],
        ["May", "May"],
        ["Jun", "June"],
        ["Jul", "July"],
        ["Aug", "August"],
        ["Sep", "September"],
        ["Oct", "October"],
        ["Nov", "November"],
        ["Dec", "December"]
    ];

    const days = Array.from(
        { length: 31 },
        (_, i) => String(i + 1).padStart(2, "0")
    );

    function maxDay(b) {
        if (!b.month || !b.year) return 31;
        const m = parseInt(monthNum[b.month] || b.month, 10), y = parseInt(b.year, 10);
        if (!(m >= 1 && m <= 12 && y >= 1)) return 31;
        return new Date(y, m, 0).getDate(); // no bad days
    }

    const validDays = days.slice(0, maxDay(birthday));

    const years = signupYears();

    const handleBirthdayChange = (field, value) => {
        const next = { ...birthday, [field]: value };
        if (next.day && next.month && next.year) {
            const d = parseInt(next.day, 10);
            if (d > maxDay(next)) next.day = ""; // drop bad day
        }
        setBirthday(next);
        touch("birthday");
        const nbComplete = !!(next.month && next.day && next.year);
        setBirthdayError(nbComplete ? getBirthdayError(next) : "");
        if (!username) return;
        if (!nbComplete) setUsernameError(T("Authentication.SignUp:Response.BirthdayMustBeSetFirst")); // on username
        else setUsernameError(getUsernameError(username));
    };

    const handleSubmit = async () => {
	if (submitting) return;
	setValidated(true);
	setSubmitting(true); setFormError("");
	var ue = getUsernameError(username), pe = getPasswordError(password, username), be = getBirthdayError(birthday);
	const bComplete = !!(birthday.month && birthday.day && birthday.year);
	if (!bComplete && username) ue = "Birthday must be set first."; // on username
	if (!bComplete) be = "";
	setUsernameError(ue); setPasswordError(pe); setBirthdayError(be);
	if (ue || pe || be) { setSubmitting(false); return; }
	try {
		let iso = birthday.year + "-" + (monthNum[birthday.month] || birthday.month) + "-" + birthday.day + "T00:00:00.000Z";
		let g = gender === "female" ? 3 : gender === "male" ? 2 : 1;
		const result = await auth.signup({
    username: username,
    password,
    gender: g,
    birthday: iso
});

		if (!result || !result.discordUrl) throw null;
		window.location.href = result.discordUrl;
		return; // keep the button disabled while the browser leaves for Discord
	} catch (e) { setFormError((e && e.message) || T("Authentication.SignUp:Response.UnknownError")); }
	setSubmitting(false);
};

    return (
        <>
            <div id="landing-page-container" className="dark-theme">
                <div className="container-fluid">
                    <section
                        className="row full-height-section rollercoaster-background"
                        id="RollerContainer"
                    >
                        <div
                            className="col-md-12 inner-full-height-section"
                            id="InnerRollerContainer"
                        >
                            <div id="action-bar-container">
                                <div id="action-bar">
                                    <a
                                        id="main-login-button"
                                        className="btn-cta-md"
                                        href="/login"
                                    >
                                        {T("Authentication.Login:Action.LogInCapitalized")}
                                    </a>
                                </div>
                            </div>

                            <div className="lower-logo-container">
                                <div id="signup-container">
                                    <div id="signup-header-container">
                                        <div id="signup-header">
                                            <div className="text-logo" />
                                        </div>
                                    </div>

                                    <div className="signup-container theme-bg rbx-login-form">
                                        <div id="signup">
                                            <h3 className="text-center signup-header">
                                                {T("Authentication.SignUp:Heading.SignupHaveFun")}
                                            </h3>

                                            <div className="signup-or-log-in new-username-pwd-rule">
                                                <div className="signup-container">
                                                    <div className="signup-input-area">
                                                        <div
                                                            className="birthday-container"
                                                            is-signup-form-dark-theme="true"
                                                        >
                                                            <div className={"form-group " + fieldState(birthdayError, birthday.month && birthday.day && birthday.year, touched.birthday || !!username || validated)}>
                                                                <label className="font-caption-header">
                                                                    {T("Authentication.SignUp:Label.Birthday")}
                                                                </label>

                                                                <div className="form-control birthday-select-group">
                                                                    <div className="rbx-select-group month">
                                                                        <select
                                                                            className="rbx-select"
                                                                            id="MonthDropdown"
                                                                            name="birthdayMonth"
                                                                            value={birthday.month}
                                                                            onChange={e =>
                                                                                handleBirthdayChange(
                                                                                    "month",
                                                                                    e.target.value
                                                                                )
                                                                            }
                                                                            disabled={
                                                                                submitting
                                                                            }
                                                                        >
                                                                            <option
                                                                                value=""
                                                                                disabled
                                                                            >
                                                                                {T("CommonUI.Controls:Label.Month")}
                                                                            </option>

                                                                            {months.map(
                                                                                ([value, label]) => (
                                                                                    <option
                                                                                        key={value}
                                                                                        value={value}
                                                                                    >
                                                                                        {label}
                                                                                    </option>
                                                                                )
                                                                            )}
                                                                        </select>
                                                                    </div>

                                                                    <div className="rbx-select-group day">
                                                                        <select
                                                                            className="rbx-select"
                                                                            id="DayDropdown"
                                                                            name="birthdayDay"
                                                                            value={birthday.day}
                                                                            onChange={e =>
                                                                                handleBirthdayChange(
                                                                                    "day",
                                                                                    e.target.value
                                                                                )
                                                                            }
                                                                            disabled={
                                                                                submitting
                                                                            }
                                                                        >
                                                                            <option
                                                                                value=""
                                                                                disabled
                                                                            >
                                                                                {T("CommonUI.Controls:Label.Day")}
                                                                            </option>

                                                                            {validDays.map(day => (
                                                                                <option
                                                                                    key={day}
                                                                                    value={day}
                                                                                >
                                                                                    {day}
                                                                                </option>
                                                                            ))}
                                                                        </select>
                                                                    </div>

                                                                    <div className="rbx-select-group year">
                                                                        <select
                                                                            className="rbx-select"
                                                                            id="YearDropdown"
                                                                            name="birthdayYear"
                                                                            value={birthday.year}
                                                                            onChange={e =>
                                                                                handleBirthdayChange(
                                                                                    "year",
                                                                                    e.target.value
                                                                                )
                                                                            }
                                                                            disabled={
                                                                                submitting
                                                                            }
                                                                        >
                                                                            <option
                                                                                value=""
                                                                                disabled
                                                                            >
                                                                                {T("CommonUI.Controls:Label.Year")}
                                                                            </option>

                                                                            {years.map(year => (
                                                                                <option
                                                                                    key={year}
                                                                                    value={year}
                                                                                >
                                                                                    {year}
                                                                                </option>
                                                                            ))}
                                                                        </select>
                                                                    </div>
                                                                </div>

                                                                <p
                                                                    id="signup-BirthdayInputValidation"
                                                                    className="form-control-label font-caption-body input-validation text-error"
                                                                >{birthdayError}</p>
                                                            </div>
                                                        </div>

                                                        <div className="form-group" hidden>
                                                            <label className="font-caption-header">
                                                                {T("Feature.VerificationUpsell:Label.EmailInputPlaceholderUnder13")}
                                                            </label>

                                                            <input
                                                                id="signup-email"
                                                                className="form-control font-body text input-field"
                                                                type="text"
                                                                autoComplete="signup-email"
                                                                placeholder={T("Feature.VerificationUpsell:Label.EmailInputPlaceholderUnder13")}
                                                                disabled={
                                                                    submitting
                                                                }
                                                            />
                                                        </div>

                                                        <div className={"form-group " + fieldState(usernameError, username, touched.username || validated)}>
                                                            <label className="font-caption-header">
                                                                {T("Authentication.Login:Label.Username")}
                                                            </label>

                                                            <input
                                                                id="signup-username"
                                                                className="form-control font-body text input-field"
                                                                type="text"
                                                                autoComplete="signup-username"
                                                                placeholder={T("Authentication.SignUp:Message.Username.NoRealNameUse")}
                                                                value={username}
                                                                onChange={e => {
                                                                    const v = e.target.value;
                                                                    setUsername(v);
                                                                    touch("username");
                                                                    if (!v) setUsernameError("");
                                                                    else if (!(birthday.month && birthday.day && birthday.year)) setUsernameError(T("Authentication.SignUp:Response.BirthdayMustBeSetFirst")); // on username
                                                                    else setUsernameError(getUsernameError(v));
                                                                }}
                                                                disabled={
                                                                    submitting
                                                                }
                                                            />

                                                            <p
                                                                id="signup-usernameInputValidation"
                                                                className={`form-control-label font-caption-body input-validation ${
                                                                    usernameError
                                                                        ? "text-error"
                                                                        : username
                                                                        ? "text-error"
                                                                        : "text-info"
                                                                }`}
                                                            >
                                                                {usernameError
                                                                    ? usernameError
                                                                    : username.length > 0
                                                                    ? ""
                                                                    : ""}
                                                            </p>
                                                        </div>

                                                        <div className={"form-group password-form-group " + fieldState(passwordError, password, touched.password || validated)}>
                                                            <label className="font-caption-header">
                                                                {T("Authentication.Login:Label.Password")}
                                                            </label>

                                                            <input
                                                                id="signup-password"
                                                                className="form-control password-with-visibility-toggle font-body text input-field"
                                                                type={
                                                                    showPassword
                                                                        ? "text"
                                                                        : "password"
                                                                }
                                                                autoComplete="new-password"
                                                                placeholder={T("Authentication.SignUp:Label.PasswordPlaceholder")}
                                                                value={password}
                                                                onChange={e => {
                                                                    const v = e.target.value;
                                                                    setPassword(v);
                                                                    touch("password");
                                                                    setPasswordError(getPasswordError(v, username));
                                                                }}
                                                                disabled={
                                                                    submitting
                                                                }
                                                            />

                                                            {password && (
                                                                <button
                                                                    type="button"
                                                                    className={`icon-password-show password-visibility-toggle ${
                                                                        showPassword
                                                                            ? "icon-password-hide-v2"
                                                                            : "icon-password-show-v2"
                                                                    }`}
                                                                    onClick={() =>
                                                                        setShowPassword(
                                                                            prev =>
                                                                                !prev
                                                                        )
                                                                    }
                                                                    aria-label={
                                                                        showPassword
                                                                            ? T("Authentication.Login:Label.HidePassword")
                                                                            : T("Authentication.Login:Label.ShowPassword")
                                                                    }
                                                                />
                                                            )}

                                                            <p
                                                                id="signup-passwordInputValidation"
                                                                className={`form-control-label font-caption-body input-validation ${
                                                                    passwordError
                                                                        ? "text-error"
                                                                        : "text-info"
                                                                }`}
                                                            >
                                                                {passwordError || ""}
                                                            </p>
                                                        </div>

                                                        <div className="gender-container">
                                                            <label className="font-caption-header">
                                                                {T("Authentication.SignUp:Label.OptionalGender")}
                                                            </label>

                                                            <div className="form-group">
                                                                <div className="form-control fake-input-lg">
                                                                    <div
                                                                        id="FemaleButton"
                                                                        className="gender-button text-lead"
                                                                        title={T("Authentication.SignUp:Label.Female")}
                                                                        role="button"
                                                                        tabIndex={0}
                                                                        onClick={() =>
                                                                            setGender(
                                                                                "female"
                                                                            )
                                                                        }
                                                                        onKeyDown={e => {
                                                                            if (
                                                                                e.key ===
                                                                                    "Enter" ||
                                                                                e.key ===
                                                                                    " "
                                                                            ) {
                                                                                e.preventDefault();
                                                                                setGender(
                                                                                    "female"
                                                                                );
                                                                            }
                                                                        }}
                                                                    >
                                                                        <div
                                                                            className={`gender-icon gender-female ${
                                                                                gender ===
                                                                                "female"
                                                                                    ? "gender-selected"
                                                                                    : ""
                                                                            }`}
                                                                        />
                                                                    </div>

                                                                    <div
                                                                        id="MaleButton"
                                                                        className="gender-button text-lead"
                                                                        title={T("Authentication.SignUp:Label.Male")}
                                                                        role="button"
                                                                        tabIndex={0}
                                                                        onClick={() =>
                                                                            setGender(
                                                                                "male"
                                                                            )
                                                                        }
                                                                        onKeyDown={e => {
                                                                            if (
                                                                                e.key ===
                                                                                    "Enter" ||
                                                                                e.key ===
                                                                                    " "
                                                                            ) {
                                                                                e.preventDefault();
                                                                                setGender(
                                                                                    "male"
                                                                                );
                                                                            }
                                                                        }}
                                                                    >
                                                                        <div
                                                                            className={`gender-icon gender-male ${
                                                                                gender ===
                                                                                "male"
                                                                                    ? "gender-selected"
                                                                                    : ""
                                                                            }`}
                                                                        />
                                                                    </div>
                                                                </div>
                                                            </div>
                                                        </div>

                                                        <div className="legal-text-container legal-text-container-top-margin">
                                                            <div className="terms-agreement">
                                                                {T("Rophix.Signup:Label.ByClicking")}{" "}
                                                                <span>{T("Authentication.Login:Action.SignUpCapitalized")}</span>
                                                                {T("Rophix.Signup:Label.YouAreAgreeingToThe")}{" "}
                                                                <a href="/info/terms">
                                                                    {T("Feature.IdVerification:Description.TermsOfUse")}
                                                                </a>{" "}
                                                                {T("Rophix.Signup:Label.IncludingTheArbitrationClauseAndYou")}{" "}
                                                                <a href="/info/privacy">
                                                                    {T("Feature.IdVerification:Description.PrivacyPolicy")}
                                                                </a>
                                                            </div>
                                                        </div>

                                                        <div className="captcha-container">
                                                            <div
                                                                id="captchaV2-1"
                                                                className="captchav2-funcaptcha-modal-body"
                                                            />
                                                        </div>

                                                        <button
                                                            id="signup-button"
                                                            type="button"
                                                            className="btn-primary-md signup-submit-button discord-override btn-full-width"
                                                            disabled={submitting}
                                                            onClick={handleSubmit}
                                                        >
                                                             <div className="discord-icon">
    <svg viewBox="0 0 24 24" fill="white" width="32" height="32">
        <path d="M19.73 5.1A19.3 19.3 0 0 0 15 3.64a13.5 13.5 0 0 0-.61 1.25 18 18 0 0 0-4.78 0A13.5 13.5 0 0 0 9 3.64a19.3 19.3 0 0 0-4.74 1.47C1.25 9.53.44 13.85.84 18.11a19.4 19.4 0 0 0 5.81 2.94c.47-.64.89-1.33 1.25-2.05-.69-.26-1.35-.58-1.97-.96.17-.13.33-.26.49-.4a13.8 13.8 0 0 0 11.16 0c.16.14.32.27.49.4-.62.38-1.28.7-1.97.96.36.72.78 1.41 1.25 2.05a19.3 19.3 0 0 0 5.81-2.94c.47-4.95-.8-9.23-3.43-13.01ZM8.02 14.86c-1.09 0-1.98-.99-1.98-2.21s.87-2.21 1.98-2.21 2 1 1.98 2.21c0 1.22-.87 2.21-1.98 2.21Zm7.96 0c-1.09 0-1.98-.99-1.98-2.21s.87-2.21 1.98-2.21 2 1 1.98 2.21c0 1.22-.87 2.21-1.98 2.21Z"/>
    </svg> <p className="discr-rw-rawr-owo">Continue with Discord</p>
</div>
                                                        </button>

                                                        <noscript>
                                                            <div className="text-danger">
                                                                <strong>
                                                                    {T("Rophix.Signup:Label.JavaScriptIsRequired")}
                                                                </strong>
                                                            </div>
                                                        </noscript>

                                                        <div
                                                            id="GeneralErrorText"
                                                            className="input-validation-large alert-warning font-bold"
                                                            style={{ display: formError ? "block" : "none" }}
                                                        >{formError}</div>
                                                    </div>
                                                </div>
                                            </div>
                                        </div>
                                    </div>
                                </div>

                                <div id="app-stores-container">
                                    <div id="app-stores">
                                        <div id="app-stores-devices">
                                            <h4>{T("Rophix.Signup:Label.RobloxOnYourDevice")}</h4>
                                        </div>

                                        <a
                                            className="app-store-logo apple-badge"
                                            href="#"
                                            title={T("Feature.Landing:Label.RobloxAppStore")}
                                        />

                                        <a
                                            className="app-store-logo google-badge"
                                            href="#"
                                            title={T("Feature.Landing:Label.GetOnGooglePlay")}
                                        />

                                        <a
                                            className="app-store-logo amazon-badge"
                                            href="#"
                                            title={T("Feature.Landing:Label.RobloxAmazonStore")}
                                        />

                                        <a
                                            className="app-store-logo xbox-badge"
                                            href="#"
                                            title={T("Feature.Landing:Label.RobloxOnXbox")}
                                        />

                                        <a
                                            className="app-store-logo microsoft-badge"
                                            href="#"
                                            title={T("Feature.Landing:Label.RobloxWindowsStore")}
                                        />
                                    </div>
                                </div>
                            </div>
                        </div>
                    </section>
                </div>
            </div>

            <RollercoasterFooter />
        </>
    );
}