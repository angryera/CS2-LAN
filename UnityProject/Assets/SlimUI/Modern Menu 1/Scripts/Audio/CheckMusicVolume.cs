using UnityEngine;

namespace SlimUI.ModernMenu
{
	public class CheckMusicVolume : MonoBehaviour
	{
		private AudioSource audioSource;

		public void Start()
		{
			UpdateVolume();
		}

		public void UpdateVolume()
		{
			if (audioSource == null)
			{
				audioSource = GetComponent<AudioSource>();
			}

			if (audioSource != null)
			{
				audioSource.volume = Mathf.Clamp01(PlayerPrefs.GetFloat("MusicVolume", 1f));
			}
		}
	}
}
