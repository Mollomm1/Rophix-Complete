Roblox.ThreeDeeThumbnails = (function () {
	var near = .1, far = 1e3;

	function load(span, m, done, fail) {
		var holder = span.parentNode || span;
		var moderation = !!(holder.getAttribute && holder.getAttribute("data-moderation-mode") != null);
		var dead = false, raf = 0, timer = 0, controls;
		function w() { return holder.clientWidth; }
		function h() { return holder.clientHeight; }

		var renderer = new THREE.WebGLRenderer({ antialias: !0, alpha: !0 });
		var dist = new THREE.Vector3(m.aabb.max.x, m.aabb.max.y, m.aabb.max.z).length() * 4;
		var fov = typeof m.camera.fov != "undefined" ? m.camera.fov : 70;
		var camera = new THREE.PerspectiveCamera(fov, w() / h(), near, Math.max(dist, far));
		var scene = new THREE.Scene();

		function render() { renderer.render(scene, camera); }
		function tick() {
			if (dead) return;
			controls.enabled && controls.update();
			TWEEN.update();
			render();
			raf = requestAnimationFrame(tick);
		}
		function resize() {
			camera.aspect = w() / h();
			camera.updateProjectionMatrix();
			renderer.setSize(w(), h());
		}
		function onResize() { clearTimeout(timer); timer = setTimeout(resize, 100); }
		function makeControls() {
			var c = new THREE.OrbitControls(camera, span, m, "static");
			if (moderation) {
				c.autoRotate = !1; c.minDistance = .1; c.noPan = !1; c.noKeys = !1; c.noResetToInitialCameraPosition = !0;
			} else {
				c.rotateSpeed = 1.5; c.zoomSpeed = 1.5; c.dynamicDampingFactor = .3;
			}
			c.addEventListener("change", render);
			return c;
		}

		new THREE.OBJMTLLoader().load(m.obj, m.mtl, function (obj) {
			if (dead) return;
			Roblox.ThumbnailUtils.addLightsToScene(scene, camera);
			scene.add(camera);
			scene.add(obj);
			renderer.setSize(w(), h());
			window.addEventListener("resize", onResize);
			controls = makeControls();
			render();
			tick();
			done && done(renderer.domElement);
		}, undefined, fail);

		return {
			dispose: function () {
				dead = true;
				cancelAnimationFrame(raf);
				clearTimeout(timer);
				window.removeEventListener("resize", onResize);
				TWEEN.removeAll();
				renderer.dispose();
				renderer.forceContextLoss && renderer.forceContextLoss();
			}
		};
	}

	return { load: load };
})();
