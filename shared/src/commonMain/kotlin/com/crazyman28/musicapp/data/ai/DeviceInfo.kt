package com.crazyman28.musicapp.data.ai

/** Total RAM in whole GB (rounded up), for "needs 8 GB RAM" warnings; 0 when unknown. */
expect fun totalRamGb(): Int

/** What the user calls this device in copy: "phone" or "computer". */
expect val thisDeviceNoun: String
