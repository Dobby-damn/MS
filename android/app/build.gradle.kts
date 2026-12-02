plugins { id("com.android.application"); id("org.jetbrains.kotlin.android") }
android {
    namespace = "com.interviewcorgi.android"
    compileSdk = 35
    defaultConfig { applicationId = "com.interviewcorgi.android"; minSdk = 29; targetSdk = 35; versionCode = 1; versionName = rootProject.file("version.txt").readText().trim() }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    kotlinOptions { jvmTarget = "17" }
}
dependencies { implementation("com.squareup.okhttp3:okhttp:4.12.0") }
